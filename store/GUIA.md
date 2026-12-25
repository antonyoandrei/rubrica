# Publicar en Microsoft Store

## 1. Cuenta y nombre

1. Regístrate como desarrollador **individual** en <https://developer.microsoft.com/microsoft-store/register>. Microsoft verificará tu identidad.
2. En Partner Center crea una app **MSIX** y reserva el nombre `Rúbrica`. Si está ocupado, prueba con `Rúbrica: firma PDF`.
3. Abre **Identidad del producto** y copia los tres valores: `Package/Identity/Name`, `Package/Identity/Publisher` y `Package/Properties/PublisherDisplayName`.

## 2. Paquete

Desde la carpeta del proyecto, con tus valores:

```powershell
powershell -ExecutionPolicy Bypass -File store\empaquetar.ps1 -Name "NOMBRE" -Publisher "CN=..." -PublisherDisplayName "TU NOMBRE PÚBLICO"
```

Si reservaste otro nombre, añade `-DisplayName "Rúbrica: firma PDF"`. Sube el archivo `dist\Rubrica_*_x64.msix`. No hay que firmarlo: lo firma Microsoft.

## 3. Formulario

- **Precio:** gratis.
- **Categoría:** Productividad.
- **Privacidad:** responde que **sí** accede a información personal y pon la URL pública de `PRIVACY.md`.
- **Contacto de soporte:** un correo que no te importe hacer público.
- **Clasificación por edades:** responde el cuestionario. La app no tiene contenido, compras ni comunicación entre usuarios.
- **Idiomas:** español (España) e inglés (Estados Unidos).

**Por qué necesita `runFullTrust`** (Opciones de envío):

> Rúbrica is a WPF desktop app (.NET Framework 4.8). It needs runFullTrust to run as a desktop process, use certificates and smart cards from the current user's Windows certificate store through CryptoAPI/CNG, and save the signed PDF in the folder of the original file chosen by the user. It does not require elevation.

**Notas para certificación:**

> To test signing, you need a certificate with a private key in the current user's Personal store. A self-signed test certificate works:
> New-SelfSignedCertificate -Subject "CN=Test" -CertStoreLocation Cert:\CurrentUser\My -KeyUsage DigitalSignature,NonRepudiation -TextExtension "2.5.29.37={text}1.3.6.1.5.5.7.3.4"
> The app follows the system language; the link at the bottom left switches between English and Spanish.
> Open a PDF, choose the certificate, optionally choose a signature image, and press "Sign". With a self-signed certificate the app warns that the issuer is not recognized; this is expected. By default the original file is replaced with the signed one; turn off "Replace the original" to keep a copy.

## 4. Ficha en español

**Descripción breve**

> Firma PDF con tu certificado digital, sin instalar Java.

**Descripción**

> Firma documentos PDF con el certificado digital que ya tienes en Windows.
>
> Arrastra el PDF, elige tu certificado y coloca la imagen de tu firma donde quieras. Sirven PNG, JPG y otros formatos, y la transparencia se conserva. Sin imagen, la firma muestra tu nombre, el emisor, la fecha y la hora.
>
> La app sustituye el original por el PDF firmado, con el mismo nombre, o guarda una copia aparte. Comprueba la firma antes de tocar el archivo.
>
> Tus documentos no salen del equipo.
>
> La firma usa el formato PAdES. Su validez legal depende de tu certificado, y la app indica si es cualificado (eIDAS). No firma PDF cifrados ni añade sello de tiempo. Rúbrica es una app independiente, sin relación con organismos públicos ni autoridades de certificación.
>
> Código abierto con licencia AGPL-3.0.

**Características**

- Certificados RSA y ECC instalados en Windows
- Firma visible con tu imagen o con tu nombre y la fecha
- Conserva las firmas anteriores del documento
- Mantiene el nombre del archivo
- Tema claro y oscuro
- En español y en inglés

**Palabras clave:** firmar pdf, firma digital, certificado digital, firma electrónica, pades

**Imágenes:** `ficha\captura-1.png`, `captura-2.png`, `captura-3.png`, `captura-4.png` (firma sin imagen) y el icono `ficha\icono-300.png`. Las capturas usan datos ficticios. En los logotipos, `poster-1440x2160.png` y `caja-2160.png`; en la imagen de Windows 16:9, `portada-1920x1080.png`.

## 5. Ficha en inglés

**Short description**

> Sign PDFs with your digital certificate. No Java needed.

**Description**

> Sign PDF documents with the digital certificate you already have in Windows.
>
> Drop the PDF, choose your certificate and place your signature image where you want it. PNG, JPG and other formats work, and transparency is kept. Without an image, the signature shows your name, the issuer, the date and the time.
>
> The app replaces the original with the signed PDF, under the same name, or saves a separate copy. It checks the signature before touching the file.
>
> Your documents never leave your computer.
>
> Signatures use the PAdES format. Their legal validity depends on your certificate, and the app tells you whether it is qualified (eIDAS). It does not sign encrypted PDFs or add timestamps. Rúbrica is an independent app, not affiliated with any public body or certification authority.
>
> Open source under the AGPL-3.0 license.

**Features**

- RSA and ECC certificates installed in Windows
- Visible signature with your image, or your name and the date
- Keeps the signatures the document already has
- Keeps the file name
- Light and dark themes
- In English and Spanish

**Keywords:** sign pdf, digital signature, digital certificate, electronic signature, pades

**Imágenes:** `ficha\captura-en-1.png`, `captura-en-2.png`, `captura-en-3.png`, `captura-en-4.png` y las mismas imágenes de marca.

## Antes de enviar

- El repositorio debe ser público para que funcionen la URL de privacidad y el enlace al código.
- Instala primero la app desde un envío privado o de prueba y firma una copia de un PDF.
