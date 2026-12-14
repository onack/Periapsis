// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;

namespace Periapsis.Sim.Contracts.Config.Expressions;

/// <summary>Resolves an <c>@</c> reference to a value (the contract instance knows its nodes, groups and data).</summary>
public interface IRefResolver
{
    object? Resolve(RefPath path, ExprContext context);
}

/// <summary>A lambda parameter in scope: a linked list, innermost first.</summary>
public sealed record ExprEnv(string Name, object? Value, ExprEnv? Parent)
{
    public bool TryGet(string name, out object? value)
    {
        for (var e = this; e is not null; e = e.Parent)
        {
            if (e.Name == name)
            {
                value = e.Value;
                return true;
            }
        }
        value = null;
        return false;
    }
}

/// <summary>Everything one evaluation needs: the world, the reference resolver, the lambda parameters in scope and the position of an iterator.</summary>
public sealed class ExprContext
{
    public ExprContext(ConfigWorld world, IRefResolver? refs = null)
    {
        World = world;
        Refs = refs;
    }

    public ConfigWorld World { get; }

    public IRefResolver? Refs { get; }

    public ExprEnv? Env { get; init; }

    /// <summary>The index of the iteration being expanded (<c>IteratorCurrentIndex()</c>).</summary>
    public int IteratorIndex { get; init; }

    /// <summary>The node the expression sits in, for the reference resolver (opaque here).</summary>
    public object? Scope { get; init; }

    /// <summary>
    /// True inside an <c>Expression</c> requirement or behaviour: a bare name that is not a lambda parameter reads the data store (the packs write <c>TouristCount &gt; 2</c> without the <c>$</c> the wiki's example uses; [P] an unset value reads as 0).
    /// </summary>
    public bool StoreIdentifiers { get; init; }

    public ExprContext With(string name, object? value) => new(World, Refs) { Env = new ExprEnv(name, value, Env), IteratorIndex = IteratorIndex, Scope = Scope, StoreIdentifiers = StoreIdentifiers };
}

/// <summary>
/// Plan 1396: evaluates a parsed expression. Strict: an unknown function or method, a wrong receiver or a type that does not fit throws <see cref="ExprException"/>; nothing is half-run.
/// The library of functions and methods is <see cref="ExprLibrary"/>.
/// </summary>
public static class ExprEvaluator
{
    /// <summary>Evaluates <paramref name="text"/> as one expression.</summary>
    public static object? Eval(string text, ExprContext context) => Eval(ExprParser.Parse(text), context);

    public static object? Eval(Expr e, ExprContext c)
    {
        switch (e)
        {
            case LiteralExpr l:
                return l.Value;
            case IdentExpr id:
                if (c.Env is not null && c.Env.TryGet(id.Name, out var bound))
                    return bound;
                if (c.StoreIdentifiers)
                    return c.World.Store.TryGetValue(id.Name, out var fromStore) ? fromStore : 0.0;
                return new BareWord(id.Name);
            case RefExpr r:
                return (c.Refs ?? throw new ExprException($"{r.Path} cannot be read here (no contract)", e.Pos)).Resolve(r.Path, c);
            case StoreExpr s:
                return c.World.Store.TryGetValue(s.Name, out var stored) ? stored : null;
            case ListExpr list:
                return list.Items.Select(i => Eval(i, c)).ToList();
            case LambdaExpr lam:
                return new LambdaValue(item => Eval(lam.Body, c.With(lam.Parameter, item)));
            case UnaryExpr u:
                return u.Op == "!" ? !ExprValues.ToBool(Eval(u.Operand, c)) : -ExprValues.ToDouble(Eval(u.Operand, c));
            case TernaryExpr t:
                return ExprValues.ToBool(Eval(t.Condition, c)) ? Eval(t.Then, c) : Eval(t.Else, c);
            case BinaryExpr b:
                return Binary(b, c);
            case CallExpr call:
                return ExprLibrary.Call(call.Name, call.Args.Select(a => Eval(a, c)).ToArray(), c, e.Pos);
            case MethodExpr m:
                return ExprLibrary.CallMethod(m.Name, Eval(m.Target, c), m.Args.Select(a => Eval(a, c)).ToArray(), c, e.Pos);
        }
        throw new ExprException("unknown expression node", e.Pos);
    }

    private static object? Binary(BinaryExpr b, ExprContext c)
    {
        if (b.Op == "&&")
            return ExprValues.ToBool(Eval(b.Left, c)) && ExprValues.ToBool(Eval(b.Right, c));
        if (b.Op == "||")
            return ExprValues.ToBool(Eval(b.Left, c)) || ExprValues.ToBool(Eval(b.Right, c));
        var l = Eval(b.Left, c);
        var r = Eval(b.Right, c);
        switch (b.Op)
        {
            case "==":
                return ExprValues.Equal(l, r);
            case "!=":
                return !ExprValues.Equal(l, r);
            case "+" when l is string || r is string:
                return ExprValues.Text(l) + ExprValues.Text(r);
        }
        var x = ExprValues.ToDouble(l);
        var y = ExprValues.ToDouble(r);
        return b.Op switch
        {
            "+" => x + y,
            "-" => x - y,
            "*" => x * y,
            "/" => x / y,
            "%" => x % y,
            "<" => x < y,
            "<=" => x <= y,
            ">" => x > y,
            ">=" => x >= y,
            _ => throw new ExprException($"unknown operator {b.Op}", b.Pos),
        };
    }

    /// <summary>Evaluates a text value: <c>"Visit @targetBody now"</c> becomes the text with each <c>@</c> chain replaced by its value shown as text.</summary>
    public static string EvalTemplate(string text, ExprContext c)
    {
        var sb = new StringBuilder();
        foreach (var part in ExprParser.ParseTemplate(text))
            sb.Append(part.Expression is null ? part.Text : ExprValues.Display(Eval(part.Expression, c), c.World.BodyShownName));
        return sb.ToString();
    }

    /// <summary>
    /// Evaluates a value of a config key the way the original reads a string-typed or untyped one [P]: as one expression when the text is one (<c>@/a1</c>, <c>@n &gt;= 2 ? @a : "none"</c>, <c>Kerbin</c>); otherwise,
    /// or when that expression cannot be evaluated as text, as text with embedded <c>@</c> chains. <paramref name="textOnly"/> (a prose key such as <c>title</c>) skips the expression reading unless the text starts with <c>@</c>.
    /// </summary>
    public static object? EvalValue(string text, ExprContext c, bool textOnly = false)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
            return "";
        if (!textOnly || trimmed[0] == '@')
        {
            if (ExprParser.TryParse(trimmed, out var tree, out _))
            {
                try
                {
                    return Eval(tree!, c);
                }
                catch (ExprException) when (textOnly)
                {
                    // a prose value that happened to start with '@' and is not one expression: read it as text
                }
            }
        }
        return EvalTemplate(trimmed, c);
    }
}
