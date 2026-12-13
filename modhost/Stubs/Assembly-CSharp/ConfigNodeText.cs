// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

/// <summary>
/// Plan 1624: the config node's public lists (<c>nodes</c>, <c>values</c>: 6 corpus DLLs), reading and writing a file (<c>Load</c>/<c>Save</c>: 5 each),
/// <c>Parse</c> and the vector/colour text helpers. The text form is docs/01's (<c>name { key = value }</c>, <c>//</c> comments); a file's top level is
/// returned as a node named <c>root</c> holding its values and nodes [P: the published ConfigNode page's <c>Load</c> returns the file's contents as one node].
/// Vectors are comma-separated numbers, colours 3 or 4 numbers 0..1 [P]; <c>WriteVector</c> writes them comma-and-space separated [H].
/// </summary>
public partial class ConfigNode
{
    /// <summary>A node's child-node list (a view over the node's own list: an edit is the node's).</summary>
    public class ConfigNodeList : IEnumerable
    {
        public List<ConfigNode> nodes;

        public ConfigNodeList(List<ConfigNode> list) => nodes = list;

        public int Count => nodes.Count;

        public ConfigNode this[int index] => nodes[index];

        /// <summary>Plan 2332 (E1): the distinct child names, in first-seen order.</summary>
        public string[] DistinctNames() => nodes.Select(n => n.name).Distinct(StringComparer.Ordinal).ToArray();

        public void Add(ConfigNode node) => nodes.Add(node);

        public void Remove(ConfigNode node) => nodes.Remove(node);

        public IEnumerator GetEnumerator() => nodes.GetEnumerator();
    }

    /// <summary>A node's value list (a view over the node's own list).</summary>
    public class ValueList : IEnumerable
    {
        public List<Value> values;

        public ValueList(List<Value> list) => values = list;

        public int Count => values.Count;

        public Value this[int index] => values[index];

        /// <summary>Plan 2332 (E1): the distinct value names, in first-seen order.</summary>
        public string[] DistinctNames() => values.Select(v => v.name).Distinct(StringComparer.Ordinal).ToArray();

        public void Add(Value value) => values.Add(value);

        public void Remove(Value value) => values.Remove(value);

        public IEnumerator GetEnumerator() => values.GetEnumerator();
    }

    public ConfigNodeList nodes => new ConfigNodeList(Nodes);

    public ValueList values => new ValueList(Values);

    // ---- text -------------------------------------------------------------------------------------------------------------------

    /// <summary>The file's contents as a node named <c>root</c>; null when the file is missing.</summary>
    public static ConfigNode Load(string fileFullName)
    {
        try
        {
            return File.Exists(fileFullName) ? Parse(File.ReadAllText(fileFullName)) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes the node's values and children (not the node's own name: the file is its contents [P]).</summary>
    public bool Save(string fileFullName) => Save(fileFullName, null);

    public bool Save(string fileFullName, string header)
    {
        try
        {
            var dir = Path.GetDirectoryName(fileFullName);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(header))
                sb.Append("// ").Append(header).Append('\n');
            foreach (var v in Values)
                sb.Append(v.name).Append(" = ").Append(v.value).Append('\n');
            foreach (var n in Nodes)
                sb.Append(n.ToString());
            File.WriteAllText(fileFullName, sb.ToString());
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Parses text into a node named <c>root</c>.</summary>
    public static ConfigNode Parse(string s)
    {
        var root = new ConfigNode("root");
        var stack = new Stack<ConfigNode>();
        stack.Push(root);
        string pendingName = null;
        foreach (var raw in (s ?? "").Replace("\r", "").Split('\n'))
        {
            var line = raw;
            var c = line.IndexOf("//", StringComparison.Ordinal);
            if (c >= 0)
                line = line.Substring(0, c);
            // Braces may share a line with names and values: split them out.
            var parts = new List<string>();
            var sbPart = new StringBuilder();
            foreach (var ch in line)
            {
                if (ch == '{' || ch == '}')
                {
                    parts.Add(sbPart.ToString());
                    sbPart.Clear();
                    parts.Add(ch.ToString());
                }
                else
                {
                    sbPart.Append(ch);
                }
            }
            parts.Add(sbPart.ToString());
            foreach (var p in parts)
            {
                var t = p.Trim();
                if (t.Length == 0)
                    continue;
                if (t == "{")
                {
                    var n = new ConfigNode(pendingName ?? "");
                    stack.Peek().Nodes.Add(n);
                    stack.Push(n);
                    pendingName = null;
                }
                else if (t == "}")
                {
                    pendingName = null;
                    if (stack.Count > 1)
                        stack.Pop();
                }
                else
                {
                    var eq = t.IndexOf('=');
                    if (eq >= 0)
                    {
                        stack.Peek().AddValue(t.Substring(0, eq).Trim(), t.Substring(eq + 1).Trim());
                        pendingName = null;
                    }
                    else
                    {
                        pendingName = t;
                    }
                }
            }
        }
        return root;
    }

    // ---- vectors and colours ----------------------------------------------------------------------------------------------------

    private static float[] Numbers(string s, int count)
    {
        var p = (s ?? "").Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        var f = new float[count];
        for (var i = 0; i < count && i < p.Length; i++)
            float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out f[i]);
        return f;
    }

    private static int Count(string s) => (s ?? "").Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length;

    private static string Join(params double[] v)
    {
        var parts = new string[v.Length];
        for (var i = 0; i < v.Length; i++)
            parts[i] = v[i].ToString("R", CultureInfo.InvariantCulture);
        return string.Join(", ", parts);
    }

    public static Vector2 ParseVector2(string vectorString)
    {
        var f = Numbers(vectorString, 2);
        return new Vector2(f[0], f[1]);
    }

    public static Vector3 ParseVector3(string vectorString)
    {
        var f = Numbers(vectorString, 3);
        return new Vector3(f[0], f[1], f[2]);
    }

    public static Vector3d ParseVector3D(string vectorString)
    {
        var p = (vectorString ?? "").Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        var d = new double[3];
        for (var i = 0; i < 3 && i < p.Length; i++)
            double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out d[i]);
        return new Vector3d(d[0], d[1], d[2]);
    }

    public static Vector4 ParseVector4(string vectorString)
    {
        var f = Numbers(vectorString, 4);
        return new Vector4(f[0], f[1], f[2], f[3]);
    }

    public static Quaternion ParseQuaternion(string quaternionString)
    {
        var f = Numbers(quaternionString, 4);
        return new Quaternion(f[0], f[1], f[2], f[3]);
    }

    /// <summary>Three or four numbers 0..1; alpha 1 when absent [P].</summary>
    public static Color ParseColor(string colorString)
    {
        var f = Numbers(colorString, 4);
        return new Color(f[0], f[1], f[2], Count(colorString) >= 4 ? f[3] : 1f);
    }

    /// <summary>Three or four numbers 0..255; alpha 255 when absent [P].</summary>
    public static Color32 ParseColor32(string colorString)
    {
        var f = Numbers(colorString, 4);
        static byte B(float v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);
        return new Color32(B(f[0]), B(f[1]), B(f[2]), Count(colorString) >= 4 ? B(f[3]) : (byte)255);
    }

    public static string WriteVector(Vector2 vector) => Join(vector.x, vector.y);

    public static string WriteVector(Vector3 vector) => Join(vector.x, vector.y, vector.z);

    public static string WriteVector(Vector3d vector) => Join(vector.x, vector.y, vector.z);

    public static string WriteVector(Vector4 vector) => Join(vector.x, vector.y, vector.z, vector.w);

    public static string WriteQuaternion(Quaternion q) => Join(q.x, q.y, q.z, q.w);

    public static string WriteColor(Color c) => Join(c.r, c.g, c.b, c.a);

    public static string WriteColor(Color32 c) => Join(c.r, c.g, c.b, c.a);

    // Plan 1633 (B9PartSwitch): a double rotation, and a matrix as 16 numbers in row order (m00, m01, ... m33) [H: the order is not published; a
    // round trip through these two is exact either way].
    public static QuaternionD ParseQuaternionD(string quaternionString)
    {
        var p = (quaternionString ?? "").Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        var d = new double[4];
        for (var i = 0; i < 4 && i < p.Length; i++)
            double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out d[i]);
        return new QuaternionD(d[0], d[1], d[2], d[3]);
    }

    public static string WriteQuaternion(QuaternionD q) => Join(q.x, q.y, q.z, q.w);

    public static Matrix4x4 ParseMatrix4x4(string matrixString)
    {
        var f = Numbers(matrixString, 16);
        var m = new Matrix4x4();
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                m[r, c] = f[r * 4 + c];
        return m;
    }

    public static string WriteMatrix4x4(Matrix4x4 m)
    {
        var v = new double[16];
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                v[r * 4 + c] = m[r, c];
        return Join(v);
    }

    public bool TryGetValue(string name, ref Vector3 value)
    {
        var s = GetValue(name);
        if (s == null || Count(s) < 3)
            return false;
        value = ParseVector3(s);
        return true;
    }

    public bool TryGetValue(string name, ref Color32 value)
    {
        var s = GetValue(name);
        if (s == null || Count(s) < 3)
            return false;
        value = ParseColor32(s);
        return true;
    }

    public bool TryGetEnum<T>(string name, ref T value, T defaultValue) where T : struct, IComparable, IFormattable, IConvertible
    {
        var s = GetValue(name);
        if (s != null && Enum.TryParse<T>(s.Trim(), true, out var v))
        {
            value = v;
            return true;
        }
        value = defaultValue;
        return false;
    }
}
