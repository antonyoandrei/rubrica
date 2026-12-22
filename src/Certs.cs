using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;

namespace Rubrica
{
    public sealed class CertItem
    {
        public X509Certificate2 Cert;
        public string Name { get; private set; }
        public string Detail { get; private set; }
        public override string ToString() => Name;

        static readonly string[] SigningUses =
            { "1.3.6.1.5.5.7.3.2", "1.3.6.1.5.5.7.3.4", "1.3.6.1.5.5.7.3.36", "1.3.6.1.4.1.311.10.3.12", "1.2.840.113583.1.1.5", "2.5.29.37.0" };

        public static List<CertItem> Load()
        {
            using (var store = new X509Store(StoreName.My, StoreLocation.CurrentUser))
            {
                store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                return store.Certificates.Cast<X509Certificate2>().Where(CanSign)
                    .Select(c => new CertItem
                    {
                        Cert = c,
                        Name = c.GetNameInfo(X509NameType.SimpleName, false),
                        Detail = $"{c.GetNameInfo(X509NameType.SimpleName, true)}, caduca el {c.NotAfter:d MMM yyyy}"
                    })
                    .OrderByDescending(c => IsQualified(c.Cert)).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
        }

        static bool CanSign(X509Certificate2 c)
        {
            if (!c.HasPrivateKey || c.NotBefore > DateTime.Now || c.NotAfter < DateTime.Now) return false;
            foreach (var e in c.Extensions)
            {
                if (e is X509KeyUsageExtension k &&
                    (k.KeyUsages & (X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation)) == 0) return false;
                if (e is X509EnhancedKeyUsageExtension u && u.EnhancedKeyUsages.Count > 0 &&
                    !u.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>().Any(o => SigningUses.Contains(o.Value))) return false;
            }
            return true;
        }

        /// <summary>Looks for the QcCompliance statement (0.4.0.1862.1.1) that eIDAS qualified certificates carry.</summary>
        public static bool IsQualified(X509Certificate2 c)
        {
            var qc = c.Extensions["1.3.6.1.5.5.7.1.3"];
            return qc != null && BitConverter.ToString(qc.RawData).Contains("06-06-04-00-8E-46-01-01");
        }
    }
}
