using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;

namespace Rubrica
{
    public sealed class CertItem
    {
        public readonly X509Certificate2 Cert;
        /// <summary>Other certificates that came with this one, to complete the chain.</summary>
        public readonly List<X509Certificate2> Extra;
        readonly Func<IntPtr, ISigningKey> open;
        public string Name { get; }
        public string Detail { get; }

        public CertItem(X509Certificate2 cert, Func<IntPtr, ISigningKey> open, List<X509Certificate2> extra = null)
        {
            Cert = cert; this.open = open; Extra = extra ?? new List<X509Certificate2>();
            Name = cert.GetNameInfo(X509NameType.SimpleName, false);
            Detail = cert.GetNameInfo(X509NameType.SimpleName, true) + L.T(", caduca el ", ", expires ") + L.Date(cert.NotAfter);
        }

        /// <summary>The window handle is where the system asks for a PIN, if it needs one.</summary>
        public ISigningKey Open(IntPtr window) => open(window);

        /// <summary>Same certificate with its texts in the current language.</summary>
        public CertItem Translated() => new CertItem(Cert, open, Extra);
        public override string ToString() => Name;

        static readonly string[] SigningUses =
            { "1.3.6.1.5.5.7.3.2", "1.3.6.1.5.5.7.3.4", "1.3.6.1.5.5.7.3.36", "1.3.6.1.4.1.311.10.3.12", "1.2.840.113583.1.1.5", "2.5.29.37.0" };

        public static bool CanSign(X509Certificate2 c)
        {
            if (c.NotBefore > DateTime.Now || c.NotAfter < DateTime.Now) return false;
            foreach (var e in c.Extensions)
            {
                if (e is X509KeyUsageExtension k &&
                    (k.KeyUsages & (X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation)) == 0) return false;
                if (e is X509EnhancedKeyUsageExtension u && u.EnhancedKeyUsages.Count > 0 &&
                    !u.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>().Any(o => SigningUses.Contains(o.Value))) return false;
            }
            return true;
        }

        /// <summary>Qualified certificates first.</summary>
        public static List<CertItem> Sort(IEnumerable<CertItem> items) =>
            items.OrderByDescending(c => IsQualified(c.Cert)).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        /// <summary>Looks for the QcCompliance statement (0.4.0.1862.1.1) that eIDAS qualified certificates carry.</summary>
        public static bool IsQualified(X509Certificate2 c)
        {
            var qc = c.Extensions["1.3.6.1.5.5.7.1.3"];
            return qc != null && BitConverter.ToString(qc.RawData).Contains("06-06-04-00-8E-46-01-01");
        }
    }
}
