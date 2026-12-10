// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Security.Cryptography;
using System.Text;

namespace PlayniteFreeGameClaimer
{
    internal static class Redemption
    {
        public static string Protect(string code)
        {
            if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 120 || code.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                throw new ArgumentException("Expected one redemption code.");
            return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(code.Trim()), null, DataProtectionScope.CurrentUser));
        }

        public static string Open(string encrypted) =>
            Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(encrypted), null, DataProtectionScope.CurrentUser));
    }
}
