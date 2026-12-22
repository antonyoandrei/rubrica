using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Org.BouncyCastle.Asn1;

namespace Rubrica
{
    /// <summary>Certificates of the current Windows user.</summary>
    public static class WindowsCerts
    {
        public static List<CertItem> Load()
        {
            using (var store = new X509Store(StoreName.My, StoreLocation.CurrentUser))
            {
                store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                return CertItem.Sort(store.Certificates.Cast<X509Certificate2>()
                    .Where(c => c.HasPrivateKey && CertItem.CanSign(c)).Select(Item));
            }
        }

        public static CertItem Item(X509Certificate2 cert) => new CertItem(cert, window => PrivateKey.Open(cert, window));
    }

    /// <summary>Windows key handle. The key never leaves its store, card or token; Windows asks for any PIN.</summary>
    sealed class PrivateKey : ISigningKey
    {
        const uint PreferCng = 0x20000, WithWindow = 0x80, CngSpec = 0xFFFFFFFF;

        [DllImport("crypt32.dll", SetLastError = true)]
        static extern bool CryptAcquireCertificatePrivateKey(IntPtr cert, uint flags, ref IntPtr window,
            out IntPtr key, out uint spec, out bool mustFree);
        [DllImport("advapi32.dll")]
        static extern bool CryptReleaseContext(IntPtr provider, uint flags);

        [DllImport("ncrypt.dll")]
        static extern int NCryptFreeObject(IntPtr handle);

        /// <summary>Owns the native handle; the framework's sealed handle type only borrows from it.</summary>
        sealed class OwnedHandle : SafeHandle
        {
            public OwnedHandle(IntPtr h, bool mustFree) : base(IntPtr.Zero, mustFree) { SetHandle(h); }
            public override bool IsInvalid => handle == IntPtr.Zero;
            protected override bool ReleaseHandle() => NCryptFreeObject(handle) == 0;
        }

        RSA rsa;
        ECDsa ec;
        CngKey cng;
        public bool IsRsa => rsa != null;

        public static PrivateKey Open(X509Certificate2 cert, IntPtr owner)
        {
            var result = new PrivateKey();
            try
            {
                // Asking for CNG lets keys imported under old providers sign with SHA-256 too.
                if (CryptAcquireCertificatePrivateKey(cert.Handle, PreferCng | (owner == IntPtr.Zero ? 0 : WithWindow),
                        ref owner, out var handle, out var spec, out var mustFree))
                {
                    if (spec == CngSpec)
                    {
                        using (var owned = new OwnedHandle(handle, mustFree))
                        using (var safe = new Microsoft.Win32.SafeHandles.SafeNCryptKeyHandle(handle, owned))
                            result.cng = CngKey.Open(safe, CngKeyHandleOpenOptions.None);
                        if (owner != IntPtr.Zero) result.cng.ParentWindowHandle = owner;
                        if (result.cng.AlgorithmGroup == CngAlgorithmGroup.Rsa) result.rsa = new RSACng(result.cng);
                        else result.ec = new ECDsaCng(result.cng);
                    }
                    else if (mustFree) CryptReleaseContext(handle, 0);
                }
                if (result.rsa == null && result.ec == null)
                {
                    result.rsa = cert.GetRSAPrivateKey();
                    if (result.rsa == null) result.ec = cert.GetECDsaPrivateKey();
                }
            }
            catch (CryptographicException e) { result.Dispose(); throw Explain(e); }
            if (result.rsa == null && result.ec == null)
                throw new SignException(L.T("No se encuentra la clave privada del certificado. Si está en una tarjeta, comprueba que esté insertada.", "The certificate's private key was not found. If it is on a card, check that the card is inserted."));
            return result;
        }

        public byte[] Sign(byte[] data)
        {
            try
            {
                if (rsa != null) return rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var raw = ec.SignData(data, HashAlgorithmName.SHA256);
                int half = raw.Length / 2;
                return new DerSequence(
                    new DerInteger(new Org.BouncyCastle.Math.BigInteger(1, raw, 0, half)),
                    new DerInteger(new Org.BouncyCastle.Math.BigInteger(1, raw, half, half))).GetEncoded("DER");
            }
            catch (CryptographicException e) { throw Explain(e); }
        }

        static SignException Explain(CryptographicException e)
        {
            switch (unchecked((uint)e.HResult))
            {
                case 0x800704C7: case 0x8010006E: case 0x80090036:
                    return new SignException(L.T("Has cancelado la firma.", "You cancelled the signature."), e);
                case 0x8010006B: return new SignException(L.T("PIN incorrecto.", "Wrong PIN."), e);
                case 0x8010006C: return new SignException(L.T("La tarjeta está bloqueada por demasiados PIN incorrectos.", "The card is locked after too many wrong PINs."), e);
                default: return new SignException(L.T("Windows no ha podido usar el certificado: ", "Windows could not use the certificate: ") + e.Message.Trim(), e);
            }
        }

        public void Dispose() { rsa?.Dispose(); ec?.Dispose(); cng?.Dispose(); }
    }
}
