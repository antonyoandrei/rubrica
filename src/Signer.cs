using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using iTextSharp.text.pdf;
using iTextSharp.text.pdf.security;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Cms;
using Org.BouncyCastle.Asn1.Ess;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Cms;
using Org.BouncyCastle.Crypto;
using BcX509 = Org.BouncyCastle.X509.X509Certificate;
using BcAttribute = Org.BouncyCastle.Asn1.Cms.Attribute;
using BcAttributeTable = Org.BouncyCastle.Asn1.Cms.AttributeTable;
using PdfRect = iTextSharp.text.Rectangle;

namespace Rubrica
{
    /// <summary>Error whose message is written for the person using the app.</summary>
    public sealed class SignException : Exception
    {
        public SignException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>Signature image, split into colour and alpha so the PDF keeps real transparency.</summary>
    public sealed class Stamp
    {
        public int Width, Height;
        public byte[] Rgb, Alpha;

        /// <summary>Longest side kept. Beyond it extra pixels only make every signed PDF heavier.</summary>
        public const int MaxSide = 1000;

        /// <summary>Image types offered. Each system decodes them with its own library.</summary>
        public static readonly string[] Types =
        {
            ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif",
#if NETFRAMEWORK
            ".tif", ".tiff", ".heic"
#endif
        };
        public static bool IsImage(string file) => Types.Any(t => file.EndsWith(t, StringComparison.OrdinalIgnoreCase));
        public static SignException Unreadable(Exception inner = null) =>
            new SignException(L.T("No se puede leer esa imagen. Prueba con un PNG o un JPG.", "That image cannot be read. Try a PNG or a JPG."), inner);

        public static Stamp FromBgra(byte[] px, int width, int height)
        {
            var s = new Stamp { Width = width, Height = height, Rgb = new byte[width * height * 3], Alpha = new byte[width * height] };
            for (int i = 0, c = 0, a = 0; i < px.Length; i += 4)
            {
                s.Rgb[c++] = px[i + 2]; s.Rgb[c++] = px[i + 1]; s.Rgb[c++] = px[i];
                s.Alpha[a++] = px[i + 3];
            }
            return s;
        }

        /// <summary>Phones store photos lying down plus an EXIF note (1 to 8) on how to turn them.</summary>
        public static byte[] Upright(byte[] px, ref int width, ref int height, int orientation)
        {
            if (orientation < 2 || orientation > 8) return px;
            int w = width, h = height, nw = orientation > 4 ? h : w, nh = orientation > 4 ? w : h;
            var turned = new byte[px.Length];
            for (int y = 0, to = 0; y < nh; y++)
                for (int x = 0; x < nw; x++, to += 4)
                {
                    int sx = orientation > 4 ? y : x, sy = orientation > 4 ? x : y;
                    if (orientation == 2 || orientation == 3 || orientation == 7 || orientation == 8) sx = w - 1 - sx;
                    if (orientation == 3 || orientation == 4 || orientation == 6 || orientation == 7) sy = h - 1 - sy;
                    Buffer.BlockCopy(px, (sy * w + sx) * 4, turned, to, 4);
                }
            width = nw; height = nh;
            return turned;
        }
    }

    /// <summary>Where the stamp goes, as fractions of the page as displayed (origin top-left).</summary>
    public struct Placement
    {
        public int Page;
        public double X, Y, W, H;
    }

    public static class Signer
    {
        /// <summary>Signs with PAdES baseline B as an incremental update: original bytes stay untouched.
        /// Without a stamp, the visible signature is a text with the name, date and issuer.</summary>
        public static byte[] Sign(byte[] pdf, CertItem item, Stamp stamp, Placement at, IntPtr owner)
        {
            var cert = item.Cert;
            var now = DateTime.Now;
            if (now < cert.NotBefore || now > cert.NotAfter)
                throw new SignException(L.T("El certificado está caducado o todavía no es válido.", "The certificate has expired or is not valid yet."));

            var chain = BuildChain(item, true, out var revoked, out _);
            if (revoked) throw new SignException(L.T("El certificado está revocado. La firma no sería válida.", "The certificate has been revoked. The signature would not be valid."));

            byte[] signed;
            using (var key = item.Open(owner))
            {
                PdfReader reader = OpenReader(pdf);
                try
                {
                    if (reader.GetCertificationLevel() == PdfSignatureAppearance.CERTIFIED_NO_CHANGES_ALLOWED)
                        throw new SignException(L.T("El autor certificó este PDF y no admite más firmas.", "The author certified this PDF and it accepts no more signatures."));

                    using (var output = new MemoryStream(pdf.Length + 131072))
                    {
                        // '\0' keeps the PDF version; true = append, so earlier signatures stay valid.
                        var stamper = PdfStamper.CreateSignature(reader, output, '\0', null, true);
                        var look = stamper.SignatureAppearance;
                        look.SignDate = now;
                        look.CertificationLevel = PdfSignatureAppearance.NOT_CERTIFIED;
                        var field = look.GetNewSigName();
                        look.SetVisibleSignature(ToPageRect(reader, at), at.Page, field);
                        if (stamp != null) DrawStamp(look, stamp);
                        else new TextMark(cert, now).Draw(look.GetLayer(2));
                        int room = 12288 + chain.Sum(c => c.RawData.Length);
                        MakeSignature.SignExternalContainer(look, new CmsContainer(chain, key), room);
                        signed = output.ToArray();
                    }
                }
                finally { reader.Close(); }
            }
            Verify(signed, pdf, cert);
            return signed;
        }

        public static int CountSignatures(byte[] pdf)
        {
            var reader = OpenReader(pdf);
            try { return reader.AcroFields.GetSignatureNames().Count; }
            finally { reader.Close(); }
        }

        static PdfReader OpenReader(byte[] pdf)
        {
            PdfReader reader;
            try { reader = new PdfReader(pdf); }
            catch (iTextSharp.text.exceptions.BadPasswordException e)
            { throw new SignException(L.T("El PDF está protegido con contraseña. Quítasela antes de firmar.", "The PDF is password-protected. Remove the password before signing."), e); }
            catch (IOException e)
            { throw new SignException(L.T("El archivo no es un PDF válido o está dañado.", "The file is not a valid PDF or is damaged."), e); }
            if (!reader.IsOpenedWithFullPermissions)
            {
                reader.Close();
                throw new SignException(L.T("El PDF tiene restringidos los cambios, así que no se puede firmar.", "The PDF restricts changes, so it cannot be signed."));
            }
            return reader;
        }

        /// <summary>Checks integrity and signature of the finished bytes before anything touches the original.</summary>
        static void Verify(byte[] signed, byte[] original, X509Certificate2 cert)
        {
            bool ok = signed.Length > original.Length;
            for (int i = 0; ok && i < original.Length; i++) ok = signed[i] == original[i];
            if (ok)
            {
                var reader = new PdfReader(signed);
                try
                {
                    var fields = reader.AcroFields;
                    var name = fields.GetSignatureNames().LastOrDefault(fields.SignatureCoversWholeDocument);
                    ok = name != null;
                    if (ok)
                    {
                        var dict = fields.GetSignatureDictionary(name);
                        var range = dict.GetAsArray(PdfName.BYTERANGE).AsLongArray();
                        var content = new byte[range[1] + range[3]];
                        Array.Copy(signed, range[0], content, 0, range[1]);
                        Array.Copy(signed, range[2], content, range[1], range[3]);
                        using (var padded = new Asn1InputStream(dict.GetAsString(PdfName.CONTENTS).GetOriginalBytes()))
                        {
                            var cms = new CmsSignedData(new CmsProcessableByteArray(content), padded.ReadObject().GetEncoded());
                            ok = cms.GetSignerInfos().GetSigners().Single().Verify(new BcX509(cert.RawData));
                        }
                    }
                }
                finally { reader.Close(); }
            }
            if (!ok) throw new SignException(L.T("La comprobación de la firma ha fallado. No se ha tocado el original.", "The signature check failed. The original has not been touched."));
        }

        /// <summary>Certificate first, then intermediates. The root is left out: validators bring their own.</summary>
        public static List<X509Certificate2> BuildChain(CertItem item, bool online, out bool revoked, out bool trusted)
        {
            var cert = item.Cert;
            using (var chain = new X509Chain())
            {
                foreach (var c in item.Extra) chain.ChainPolicy.ExtraStore.Add(c);
                chain.ChainPolicy.RevocationMode = online ? X509RevocationMode.Online : X509RevocationMode.NoCheck;
                chain.ChainPolicy.RevocationFlag = X509RevocationFlag.EndCertificateOnly;
                chain.ChainPolicy.UrlRetrievalTimeout = TimeSpan.FromSeconds(5);
                chain.Build(cert);
                revoked = chain.ChainStatus.Any(s => (s.Status & X509ChainStatusFlags.Revoked) != 0);
                const X509ChainStatusFlags bad = X509ChainStatusFlags.UntrustedRoot | X509ChainStatusFlags.PartialChain
                    | X509ChainStatusFlags.NotSignatureValid | X509ChainStatusFlags.ExplicitDistrust | X509ChainStatusFlags.Revoked;
                trusted = !chain.ChainStatus.Any(s => (s.Status & bad) != 0);
                var list = new List<X509Certificate2> { cert };
                foreach (var e in chain.ChainElements.Cast<X509ChainElement>().Skip(1))
                    if (!e.Certificate.SubjectName.RawData.SequenceEqual(e.Certificate.IssuerName.RawData))
                        list.Add(new X509Certificate2(e.Certificate.RawData));
                return list;
            }
        }

        static void DrawStamp(PdfSignatureAppearance look, Stamp stamp)
        {
            var image = iTextSharp.text.Image.GetInstance(stamp.Width, stamp.Height, 3, 8, stamp.Rgb);
            if (stamp.Alpha.Any(a => a != 255))
            {
                var mask = iTextSharp.text.Image.GetInstance(stamp.Width, stamp.Height, 1, 8, stamp.Alpha);
                mask.MakeMask();
                image.ImageMask = mask;
            }
            // Layer 2 is the visible one. Only the image goes in: no fill, border or text.
            var layer = look.GetLayer(2);
            layer.AddImage(image, layer.Width, 0, 0, layer.Height, 0, 0);
        }

        /// <summary>Displayed fractions to the rotated MediaBox space that iText expects.</summary>
        static PdfRect ToPageRect(PdfReader reader, Placement p)
        {
            var media = reader.GetPageSize(p.Page);
            var crop = reader.GetCropBox(p.Page);
            float left = Math.Max(crop.Left, media.Left), right = Math.Min(crop.Right, media.Right);
            float bottom = Math.Max(crop.Bottom, media.Bottom), top = Math.Min(crop.Top, media.Top);
            double w = right - left, h = top - bottom;
            double u0 = p.X, u1 = p.X + p.W, v0 = 1 - p.Y - p.H, v1 = 1 - p.Y;
            double a0, a1, b0, b1;
            switch (reader.GetPageRotation(p.Page))
            {
                case 90:
                    a0 = bottom + u0 * h; a1 = bottom + u1 * h;
                    b0 = media.Right - right + v0 * w; b1 = media.Right - right + v1 * w;
                    break;
                case 180:
                    a0 = media.Right - right + u0 * w; a1 = media.Right - right + u1 * w;
                    b0 = media.Top - top + v0 * h; b1 = media.Top - top + v1 * h;
                    break;
                case 270:
                    a0 = media.Top - top + u0 * h; a1 = media.Top - top + u1 * h;
                    b0 = left + v0 * w; b1 = left + v1 * w;
                    break;
                default:
                    a0 = left + u0 * w; a1 = left + u1 * w;
                    b0 = bottom + v0 * h; b1 = bottom + v1 * h;
                    break;
            }
            return new PdfRect((float)a0, (float)b0, (float)a1, (float)b1);
        }

        // ---- CMS (CAdES baseline attributes, as PAdES requires) ----

        sealed class CmsContainer : IExternalSignatureContainer
        {
            readonly List<X509Certificate2> chain;
            readonly ISigningKey key;
            public CmsContainer(List<X509Certificate2> chain, ISigningKey key) { this.chain = chain; this.key = key; }

            public void ModifySigningDictionary(PdfDictionary d)
            {
                d.Put(PdfName.FILTER, PdfName.ADOBE_PPKLITE);
                d.Put(PdfName.SUBFILTER, PdfName.ETSI_CADES_DETACHED);
            }

            public byte[] Sign(Stream data)
            {
                var certs = chain.Select(c => new BcX509(c.RawData)).ToList();
                var info = new SignerInfoGeneratorBuilder()
                    .WithSignedAttributeGenerator(new CadesAttributes(certs[0]))
                    .Build(new KeySignatureFactory(key), certs[0]);
                var gen = new CmsSignedDataGenerator();
                gen.AddSignerInfoGenerator(info);
                foreach (var c in certs) gen.AddCertificate(c);
                using (var content = new MemoryStream())
                {
                    data.CopyTo(content);
                    return gen.Generate(new CmsProcessableByteArray(content.ToArray()), false).GetEncoded("DER");
                }
            }
        }

        /// <summary>content-type, message-digest and signing-certificate-v2. PAdES forbids signing-time here (it lives in /M).</summary>
        sealed class CadesAttributes : CmsAttributeTableGenerator
        {
            readonly BcX509 cert;
            public CadesAttributes(BcX509 cert) { this.cert = cert; }

            public BcAttributeTable GetAttributes(IDictionary<CmsAttributeTableParameter, object> p)
            {
                byte[] hash;
                using (var sha = SHA256.Create()) hash = sha.ComputeHash(cert.GetEncoded());
                var issuer = new IssuerSerial(new GeneralNames(new GeneralName(cert.IssuerDN)), new DerInteger(cert.SerialNumber));
                var signingCert = new SigningCertificateV2(new[] { new EssCertIDv2(hash, issuer) });
                return new BcAttributeTable(new Asn1EncodableVector(
                    new BcAttribute(CmsAttributes.ContentType, new DerSet((DerObjectIdentifier)p[CmsAttributeTableParameter.ContentType])),
                    new BcAttribute(CmsAttributes.MessageDigest, new DerSet(new DerOctetString((byte[])p[CmsAttributeTableParameter.Digest]))),
                    new BcAttribute(PkcsObjectIdentifiers.IdAASigningCertificateV2, new DerSet(signingCert))));
            }
        }

        sealed class KeySignatureFactory : ISignatureFactory
        {
            readonly ISigningKey key;
            public KeySignatureFactory(ISigningKey key) { this.key = key; }
            public object AlgorithmDetails => key.IsRsa
                ? new AlgorithmIdentifier(PkcsObjectIdentifiers.Sha256WithRsaEncryption, DerNull.Instance)
                : new AlgorithmIdentifier(X9ObjectIdentifiers.ECDsaWithSha256);
            public IStreamCalculator<IBlockResult> CreateCalculator() => new Calculator(key);

            sealed class Calculator : IStreamCalculator<IBlockResult>
            {
                readonly ISigningKey key;
                readonly MemoryStream buffer = new MemoryStream();
                public Calculator(ISigningKey key) { this.key = key; }
                public Stream Stream => buffer;
                public IBlockResult GetResult() => new Result(key.Sign(buffer.ToArray()));
            }

            sealed class Result : IBlockResult
            {
                readonly byte[] value;
                public Result(byte[] value) { this.value = value; }
                public byte[] Collect() => value;
                public int Collect(byte[] buf, int off) { value.CopyTo(buf, off); return value.Length; }
#if !NETFRAMEWORK
                public int Collect(Span<byte> output) { value.CopyTo(output); return value.Length; }
#endif
                public int GetMaxResultLength() => value.Length;
            }
        }
    }

    /// <summary>A private key that signs with SHA-256. It never leaves wherever it lives.</summary>
    public interface ISigningKey : IDisposable
    {
        bool IsRsa { get; }
        /// <summary>PKCS#1 v1.5 for RSA, DER sequence for ECDSA.</summary>
        byte[] Sign(byte[] data);
    }
}
