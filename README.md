<img src="store/ficha/icono.svg" width="96" alt="">

# Rúbrica

[English](README.en.md)

Firma PDF con tu certificado digital en Windows y Linux. Gratis, sin Java, en español y en inglés. En Windows es un solo archivo de menos de 6 MB.

![Rúbrica con un contrato de ejemplo listo para firmar](store/ficha/captura-1.png)

- Firma PAdES (perfil B-B, SHA-256) con certificados RSA o ECC.
- Coloca una imagen como firma visible: PNG, JPG, WebP, BMP o GIF, y en Windows también TIFF, y HEIC si Windows ya puede abrirlo. Si es transparente, se conserva así, sin fondo, borde ni texto.
- Sin imagen, pone tu nombre, el emisor del certificado, la fecha y la hora.
- Sustituye el original con el mismo nombre, o guarda una copia `_firmado`.
- Conserva las firmas anteriores del documento.
- Comprueba la firma antes de tocar el original.

## Descarga

En Windows, lo más cómodo es instalarla desde [Microsoft Store](https://apps.microsoft.com/detail/9PJNLKHWCZXZ): no sale el aviso de editor desconocido y se actualiza con la Store.

También puedes descargarla de la sección [Releases](https://github.com/antonyoandrei/rubrica/releases/latest) de este repositorio. Cada versión incluye los SHA-256 de sus archivos. No la descargues de otros sitios.

| Sistema | Archivo | Descarga | En disco |
|---|---|---|---|
| Windows | `Rubrica.exe` | 5,4 MB | 5,4 MB |
| Ubuntu, Debian | `.deb` | 18,4 MB | 55 MB |
| Otras distribuciones Linux | `.tar.gz` | 24,0 MB | 55 MB |

La de Linux pesa más porque incluye .NET y el visor de PDF, que en Windows ya vienen con el sistema.

### Windows 10 y 11 (64 bits)

Instálala desde [Microsoft Store](https://apps.microsoft.com/detail/9PJNLKHWCZXZ), o descarga `Rubrica.exe` y ábrelo. El `.exe` no necesita instalación. Para comprobar el archivo:

```powershell
Get-FileHash Rubrica.exe
```

### Linux (64 bits, x86-64)

En Ubuntu 22.04, Debian 12 o posteriores, descarga el `.deb` e instálalo:

```bash
sudo apt install ./rubrica_*_amd64.deb
```

Después aparece en el menú de aplicaciones. Para quitarla: `sudo apt remove rubrica`.

En otras distribuciones con glibc, descarga el `.tar.gz` y ejecútalo sin instalar:

```bash
tar xf rubrica-*-linux-x64.tar.gz
./rubrica-*/rubrica
```

Necesita OpenSSL, fontconfig y las bibliotecas de X11, que casi todos los escritorios incluyen. En Wayland funciona con XWayland. Para comprobar un archivo usa `sha256sum`.

La versión Linux se ha probado en Ubuntu 24.04.

## Uso

1. Arrastra un PDF a la ventana.
2. Elige el certificado y, si quieres, una imagen de tu firma. Una foto en JPG lleva su fondo; para que no tape el documento, usa un PNG transparente.
3. Ve a la página donde quieres firmar y arrastra la firma a su sitio.
4. Pulsa **Firmar**.

Con el teclado: `Ctrl+O` abre, `RePág` y `AvPág` cambian de página, las flechas mueven la firma y `+` / `-` cambian su tamaño.

La app usa el idioma del sistema. Para cambiarlo, pulsa **English** o **Español** abajo a la izquierda.

### Actualizaciones

Al abrirse, la app mira en este repositorio si hay una versión nueva y comprueba el SHA-256 de lo que descarga.

- **Windows y `.tar.gz`:** se actualiza sola. La versión nueva se usa la próxima vez que la abres, o al momento con **Reiniciar con la versión…**, abajo.
- **`.deb`:** aparece **Instalar la versión…** abajo. Linux te pide la contraseña para instalarla.
- **Microsoft Store:** la actualiza la Store.

Las versiones 1.2.0 y anteriores no se actualizan solas: descarga la nueva una vez. Para desactivarlo, cierra la app y añade la línea `actualizar=no` a `%APPDATA%\Rubrica\ajustes.ini` (en Linux, `~/.config/Rubrica/ajustes.ini`).

### Certificados

- **Windows:** usa los certificados instalados en Windows.
- **Linux:** abre tu archivo `.p12` o `.pfx`. La contraseña se pide cada vez que abres la app y no se guarda. No usa DNIe, tarjetas ni los certificados guardados en Firefox o Chrome; si el tuyo está en el navegador, expórtalo antes a `.p12`.

## Validez

La validez legal depende del certificado, no de la imagen. La app indica si es cualificado (eIDAS).
Puedes comprobar un PDF firmado en [VALIDe](https://valide.redsara.es).

No añade sello de tiempo ni firma PDF cifrados. No sustituye a AutoFirma en las webs que la abren desde el navegador.

## Privacidad

Los documentos no salen del equipo. Más detalles en la [política de privacidad](PRIVACY.md).

## Compilar

Este repositorio es solo para descargar la app y consultar su código. No acepta contribuciones.

Las dos versiones se compilan con el SDK de .NET 8. La de Windows, desde Windows:

```powershell
dotnet build src -c Release -o build
```

El resultado es `build\Rubrica.exe`. Las DLL que aparecen al lado no hacen falta.

La de Linux, desde cualquier sistema. El segundo paso crea el `.deb` y el `.tar.gz`, y necesita `dpkg-deb`:

```bash
dotnet publish linux -c Release -o build-linux
bash linux/empaquetar.sh build-linux dist
```

## Licencia

[AGPL-3.0](LICENSE.md), exigida por iTextSharp 5. Las licencias de las bibliotecas incluidas están en [THIRD-PARTY.md](THIRD-PARTY.md).
