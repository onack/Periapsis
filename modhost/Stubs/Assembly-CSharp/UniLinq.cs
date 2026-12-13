// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

// Plan 1620 (ADR-020): the game's own copy of the query operators (namespace UniLinq, in the game's assembly) that 3 corpus DLLs call instead of
// System.Linq (the load census: Dynamic Battery Storage, SystemHeat, Kerbal Actuators). Each member is one the corpus binds (modsigs signature) and
// forwards to the framework's operator of the same meaning.
namespace UniLinq
{
    /// <summary>A group of elements with a key (the game's own interface: <c>GroupBy</c> returns it).</summary>
    public interface IGrouping<TKey, TElement> : IEnumerable<TElement>
    {
        TKey Key { get; }
    }

    internal sealed class Grouping<TKey, TElement> : IGrouping<TKey, TElement>
    {
        private readonly System.Linq.IGrouping<TKey, TElement> _inner;

        public Grouping(System.Linq.IGrouping<TKey, TElement> inner) => _inner = inner;

        public TKey Key => _inner.Key;

        public IEnumerator<TElement> GetEnumerator() => _inner.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public static partial class Enumerable
    {
        public static TSource FirstOrDefault<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate) => System.Linq.Enumerable.FirstOrDefault(source, predicate);

        public static TSource FirstOrDefault<TSource>(this IEnumerable<TSource> source) => System.Linq.Enumerable.FirstOrDefault(source);

        public static bool Any<TSource>(this IEnumerable<TSource> source) => System.Linq.Enumerable.Any(source);

        public static bool Any<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate) => System.Linq.Enumerable.Any(source, predicate);

        public static bool Contains<TSource>(this IEnumerable<TSource> source, TSource value) => System.Linq.Enumerable.Contains(source, value);

        public static int Count<TSource>(this IEnumerable<TSource> source) => System.Linq.Enumerable.Count(source);

        public static int Count<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate) => System.Linq.Enumerable.Count(source, predicate);

        public static IEnumerable<TSource> Except<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second) => System.Linq.Enumerable.Except(first, second);

        public static IEnumerable<IGrouping<TKey, TSource>> GroupBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
            System.Linq.Enumerable.Select(System.Linq.Enumerable.GroupBy(source, keySelector), g => (IGrouping<TKey, TSource>)new Grouping<TKey, TSource>(g));

        public static int Max<TSource>(this IEnumerable<TSource> source, Func<TSource, int> selector) => System.Linq.Enumerable.Max(source, selector);

        public static IEnumerable<TResult> OfType<TResult>(this IEnumerable source) => System.Linq.Enumerable.OfType<TResult>(source);

        public static IEnumerable<TResult> Select<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, TResult> selector) => System.Linq.Enumerable.Select(source, selector);

        public static IEnumerable<TResult> SelectMany<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, IEnumerable<TResult>> selector) =>
            System.Linq.Enumerable.SelectMany(source, selector);

        public static float Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, float> selector) => System.Linq.Enumerable.Sum(source, selector);

        public static TSource[] ToArray<TSource>(this IEnumerable<TSource> source) => System.Linq.Enumerable.ToArray(source);

        public static List<TSource> ToList<TSource>(this IEnumerable<TSource> source) => System.Linq.Enumerable.ToList(source);

        public static IEnumerable<TSource> Where<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate) => System.Linq.Enumerable.Where(source, predicate);

        // Plan 1642 (the autopilot and flight-engineer mods).
        public static TSource First<TSource>(this IEnumerable<TSource> source) => System.Linq.Enumerable.First(source);

        /// <summary>Plan 2332 (G): the first item that matches (RealFuels' tank code, the census's UniLinq.Enumerable.First with a predicate).</summary>
        public static TSource First<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate) => System.Linq.Enumerable.First(source, predicate);

        public static TSource Last<TSource>(this IEnumerable<TSource> source) => System.Linq.Enumerable.Last(source);

        public static double Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, double> selector) => System.Linq.Enumerable.Sum(source, selector);

        public static int Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, int> selector) => System.Linq.Enumerable.Sum(source, selector);

        public static IEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(this IEnumerable<TSource> source, Func<TSource, IEnumerable<TCollection>> collectionSelector,
            Func<TSource, TCollection, TResult> resultSelector) => System.Linq.Enumerable.SelectMany(source, collectionSelector, resultSelector);

        public static IOrderedEnumerable<TSource> OrderByDescending<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
            new Ordered<TSource>(System.Linq.Enumerable.OrderByDescending(source, keySelector));

        public static IOrderedEnumerable<TSource> OrderBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) =>
            new Ordered<TSource>(System.Linq.Enumerable.OrderBy(source, keySelector));

        // Plan 2017: the three members the corpus binds that the stand-in lacked (the load census, `MISSING` rows of UniLinq.Enumerable): KSPBurst's
        // ExtractArchive binds Reverse and CollectPluginChanges binds Concat, so its Burst package search threw MissingMethodException; KSPCommunityFixes
        // binds All.
        public static IEnumerable<TSource> Reverse<TSource>(this IEnumerable<TSource> source) => System.Linq.Enumerable.Reverse(source);

        public static IEnumerable<TSource> Concat<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second) => System.Linq.Enumerable.Concat(first, second);

        public static bool All<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate) => System.Linq.Enumerable.All(source, predicate);
    }

    /// <summary>Plan 1642: the game's ordered sequence (its own interface, as <c>OrderBy</c> returns it).</summary>
    public interface IOrderedEnumerable<TElement> : IEnumerable<TElement>
    {
    }

    internal sealed class Ordered<T> : IOrderedEnumerable<T>
    {
        private readonly IEnumerable<T> _items;

        public Ordered(IEnumerable<T> items) => _items = items;

        public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _items.GetEnumerator();
    }
}
