<img src="store/ficha/icono.svg" width="96" alt="">

# Rúbrica

[Español](README.md)

Sign PDFs with your digital certificate on Windows and Linux. Free, no Java, in English and Spanish. On Windows it is a single file under 6 MB.

![Rúbrica with a sample contract ready to sign](store/ficha/captura-en-1.png)

- PAdES signatures (B-B profile, SHA-256) with RSA or ECC certificates.
- Place an image as the visible signature: PNG, JPG, WebP, BMP or GIF, plus TIFF on Windows, and HEIC if Windows can already open it. Transparency is kept, with no added background, border or text.
- Without an image, it shows your name, the certificate issuer, the date and the time.
- Replaces the original under the same name, or saves a `_signed` copy.
- Keeps the signatures the document already has.
- Checks the new signature before touching the original.

## Download

On Windows, the easiest way is to install it from [Microsoft Store](https://apps.microsoft.com/detail/9PJNLKHWCZXZ): there is no unknown publisher warning, and the Store keeps it up to date.

You can also download it from this repository's [Releases](https://github.com/antonyoandrei/rubrica/releases/latest). Each version lists the SHA-256 of its files. Do not download it from anywhere else.

| System | File | Download | On disk |
|---|---|---|---|
| Windows | `Rubrica.exe` | 5.4 MB | 5.4 MB |
| Ubuntu, Debian | `.deb` | 18.4 MB | 55 MB |
| Other Linux distributions | `.tar.gz` | 24.0 MB | 55 MB |

The Linux version is larger because it includes .NET and the PDF viewer, which Windows already has.

### Windows 10 and 11 (64-bit)

Install it from [Microsoft Store](https://apps.microsoft.com/detail/9PJNLKHWCZXZ), or download `Rubrica.exe` and open it. The `.exe` needs no installation. To check the file:

```powershell
Get-FileHash Rubrica.exe
```

### Linux (64-bit, x86-64)

On Ubuntu 22.04, Debian 12 or later, download the `.deb` and install it:

```bash
sudo apt install ./rubrica_*_amd64.deb
```

It then appears in your applications menu. To remove it: `sudo apt remove rubrica`.

On other glibc distributions, download the `.tar.gz` and run it without installing:

```bash
tar xf rubrica-*-linux-x64.tar.gz
./rubrica-*/rubrica
```

It needs OpenSSL, fontconfig and the X11 libraries, which almost every desktop includes. On Wayland it runs through XWayland. Use `sha256sum` to check a file.

The Linux version has been tested on Ubuntu 24.04.

## Use

1. Drop a PDF on the window.
2. Choose the certificate and, if you want, an image of your signature. A JPG photo brings its background along; use a transparent PNG to avoid covering the document.
3. Go to the page you want to sign and drag the signature into place.
4. Press **Sign**.

Keyboard: `Ctrl+O` opens a file, `Page Up` and `Page Down` change page, the arrow keys move the signature, and `+` / `-` resize it.

The app follows the system language. To change it, press **Español** or **English** at the bottom left.

### Updates

When it opens, the app checks this repository for a new version and verifies the SHA-256 of what it downloads.

- **Windows and `.tar.gz`:** it updates itself. The new version is used the next time you open it, or right away with **Restart with version…** at the bottom.
- **`.deb`:** **Install version…** appears at the bottom. Linux asks for your password to install it.
- **Microsoft Store:** the Store updates it.

Versions 1.2.0 and earlier do not update themselves: download the new one once. To turn this off, close the app and add the line `actualizar=no` to `%APPDATA%\Rubrica\ajustes.ini` (on Linux, `~/.config/Rubrica/ajustes.ini`).

### Certificates

- **Windows:** uses the certificates installed in Windows.
- **Linux:** opens your `.p12` or `.pfx` file. It asks for the password each time you open the app and never saves it. It does not use smart cards or the certificates stored in Firefox or Chrome; if yours is in the browser, export it to `.p12` first.

## Validity

Legal validity depends on the certificate, not on the image. The app tells you whether it is qualified (eIDAS).

It does not add timestamps or sign encrypted PDFs.

## Privacy

Documents never leave your computer. See the [privacy policy](PRIVACY.md#privacy-policy).

## Build

This repository is for downloading the app and reading its code. It does not accept contributions.

Both versions build with the .NET 8 SDK. The Windows one, from Windows:

```powershell
dotnet build src -c Release -o build
```

The result is `build\Rubrica.exe`. The DLLs next to it are not needed.

The Linux one, from any system. The second step creates the `.deb` and the `.tar.gz`, and needs `dpkg-deb`:

```bash
dotnet publish linux -c Release -o build-linux
bash linux/empaquetar.sh build-linux dist
```

## License

[AGPL-3.0](LICENSE.md), required by iTextSharp 5. The licenses of the bundled libraries are in [THIRD-PARTY.md](THIRD-PARTY.md).
