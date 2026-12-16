using System;
using System.Collections;
using System.Runtime.CompilerServices;

public static partial class CIM2HiDpiV1
{
    // Native lifetime changes must not alter lookup of retained managed labels.
    private sealed class FontLabelIdentityComparer : IEqualityComparer
    {
        internal static readonly FontLabelIdentityComparer Instance = new FontLabelIdentityComparer();

        bool IEqualityComparer.Equals(object left, object right)
        {
            return Object.ReferenceEquals(left, right);
        }

        int IEqualityComparer.GetHashCode(object key)
        {
            return RuntimeHelpers.GetHashCode(key);
        }
    }
}
