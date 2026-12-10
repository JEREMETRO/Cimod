using System;
using System.Collections;
using System.Reflection;
using System.Runtime.Serialization;

public static class HidpiLabelIdentityHarness
{
    private const BindingFlags Fields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly string[] LabelTables = {
        "HiDpiFontLabelIndex",
        "HiDpiDrawWatches",
        "HiDpiDrawLabels",
        "HiDpiNativeLabelBounds",
        "HiDpiHudLabels",
        "HiDpiLineTitles"
    };

    private sealed class MutableKey
    {
        internal bool Destroyed;

        public override bool Equals(object value)
        {
            MutableKey other = value as MutableKey;
            return !Destroyed && other != null && !other.Destroyed;
        }

        public override int GetHashCode() { return Destroyed ? 103 : 7; }
    }

    public static int Main(string[] args)
    {
        try
        {
            Assembly assembly = Assembly.LoadFrom(args[0]);
            Type helper = assembly.GetType("CIM2HiDpiV1", true);
            Type labelType = assembly.GetType("UILabel", true);
            int failures = 0;
            foreach (string name in LabelTables)
            {
                Hashtable table = (Hashtable)helper.GetField(name, Fields).GetValue(null);
                if (!ValidateMutableHash(table))
                {
                    Console.Error.WriteLine(name + " cannot look up and remove a key after its hash changes.");
                    failures++;
                    continue;
                }
                if (!ValidateReferences(table, labelType))
                {
                    Console.Error.WriteLine(name + " did not preserve independent keys.");
                    failures++;
                    continue;
                }
                Console.WriteLine(name + " lookup and removal passed.");
            }
            return failures == 0 ? 0 : 2;
        }
        catch (Exception error)
        {
            for (Exception cause = error; cause != null; cause = cause.InnerException)
                Console.Error.WriteLine(cause.GetType().FullName + " " + cause.Message);
            return 3;
        }
    }

    private static bool ValidateMutableHash(Hashtable table)
    {
        MutableKey key = new MutableKey();
        object stored = new object();
        table.Add(key, stored);
        key.Destroyed = true;
        bool located = ReferenceEquals(table[key], stored) && table.ContainsKey(key);
        table.Remove(key);
        return located && table.Count == 0;
    }

    private static bool ValidateReferences(Hashtable table, Type labelType)
    {
        // Exercise the real managed Unity types without creating game objects
        // or invoking native Unity getters.
        object first = FormatterServices.GetUninitializedObject(labelType);
        object second = FormatterServices.GetUninitializedObject(labelType);
        object firstValue = new object();
        object secondValue = new object();
        table.Add(first, firstValue);
        table.Add(second, secondValue);
        bool valuesMatch = ReferenceEquals(table[first], firstValue) && ReferenceEquals(table[second], secondValue);
        table.Remove(first);
        bool removedFirst = table.Count == 1 && !table.ContainsKey(first) && table.ContainsKey(second);
        table.Remove(second);
        if (!valuesMatch || !removedFirst || table.Count != 0) return false;

        MutableKey equalA = new MutableKey();
        MutableKey equalB = new MutableKey();
        table.Add(equalA, firstValue);
        table.Add(equalB, secondValue);
        return table.Count == 2 && ReferenceEquals(table[equalA], firstValue) &&
               ReferenceEquals(table[equalB], secondValue);
    }
}
