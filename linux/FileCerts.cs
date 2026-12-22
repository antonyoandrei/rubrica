using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;

namespace Rubrica
{
    /// <summary>Certificates from a .p12 or .pfx file. Key and password stay in memory only.</summary>
    static class FileCerts
    {
        public static List<CertItem> Load(string file, string password)
        {
            var bytes = File.ReadAllBytes(file);
            // Neither reader opens everything: .NET depends on OpenSSL 3, which rejects the RC2 of old exports,
            // and Bouncy Castle misreads accented passwords in modern ones.
            var keys = new List<(X509Certificate2 Cert, AsymmetricKeyParameter Key)>();
            List<X509Certificate2> all;
            try { all = ReadModern(bytes, password, keys); }
            catch (Exception e) when (e is CryptographicException || e is PlatformNotSupportedException)
            { keys.Clear(); all = ReadOld(bytes, password, keys); }

            var found = keys.Where(k => CertItem.CanSign(k.Cert))
                .Select(k => new CertItem(k.Cert, _ => new FileKey(k.Key), all.Where(c => c.Thumbprint != k.Cert.Thumbprint).ToList())).ToList();
            if (found.Count == 0)
                throw new SignException(L.T("El archivo no contiene ningún certificado vigente que sirva para firmar.", "The file has no valid certificate that can sign."));
            return CertItem.Sort(found);
        }

        static List<X509Certificate2> ReadModern(byte[] bytes, string password, List<(X509Certificate2, AsymmetricKeyParameter)> keys)
        {
            var store = new X509Certificate2Collection();
            store.Import(bytes, password, X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
            foreach (var c in store.Where(c => c.HasPrivateKey))
            {
                using AsymmetricAlgorithm key = (AsymmetricAlgorithm)c.GetRSAPrivateKey() ?? c.GetECDsaPrivateKey();
                if (key != null) keys.Add((new X509Certificate2(c.RawData), PrivateKeyFactory.CreateKey(key.ExportPkcs8PrivateKey())));
            }
            return store.Select(c => new X509Certificate2(c.RawData)).ToList();
        }

        static List<X509Certificate2> ReadOld(byte[] bytes, string password, List<(X509Certificate2, AsymmetricKeyParameter)> keys)
        {
            var store = new Pkcs12StoreBuilder().Build();
            try { store.Load(new MemoryStream(bytes, false), password.ToCharArray()); }
            catch (IOException e) when (e.Message.Contains("password"))
            { throw new SignException(L.T("Contraseña incorrecta.", "Wrong password."), e); }
            catch (Exception e)
            { throw new SignException(L.T("El archivo no es un certificado .p12 o .pfx válido.", "The file is not a valid .p12 or .pfx certificate."), e); }

            var all = store.Aliases.Select(store.GetCertificate).Where(c => c != null)
                .Concat(store.Aliases.Where(store.IsKeyEntry).SelectMany(a => store.GetCertificateChain(a) ?? Array.Empty<X509CertificateEntry>()))
                .Select(c => c.Certificate).Distinct().Select(c => new X509Certificate2(c.GetEncoded())).ToList();
            foreach (var alias in store.Aliases.Where(store.IsKeyEntry))
            {
                var key = store.GetKey(alias).Key;
                var own = store.GetCertificate(alias)?.Certificate;
                if (own != null && (key is RsaKeyParameters || key is ECKeyParameters)) keys.Add((new X509Certificate2(own.GetEncoded()), key));
            }
            return all;
        }

        sealed class FileKey : ISigningKey
        {
            readonly AsymmetricKeyParameter key;
            public FileKey(AsymmetricKeyParameter key) { this.key = key; }
            public bool IsRsa => key is RsaKeyParameters;
            public byte[] Sign(byte[] data)
            {
                var signer = SignerUtilities.GetSigner(IsRsa ? "SHA-256withRSA" : "SHA-256withECDSA");
                signer.Init(true, key);
                signer.BlockUpdate(data, 0, data.Length);
                return signer.GenerateSignature();
            }
            public void Dispose() { }
        }
    }
}
