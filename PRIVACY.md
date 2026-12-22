# Política de privacidad de Rúbrica

[English](#privacy-policy)

Última actualización: 22 de diciembre de 2026

Rúbrica funciona en tu equipo. No tiene cuentas, publicidad ni analítica, y el desarrollador no recibe ningún dato tuyo.

## Qué datos usa

- **Documentos PDF:** se leen y se firman en tu equipo. No se envían a ningún servidor.
- **Certificado digital en Windows:** la app usa los certificados instalados en Windows. No copia ni guarda la clave privada. Si hace falta un PIN, lo pide Windows.
- **Certificado digital en Linux:** la app lee el archivo `.p12` o `.pfx` que eliges. La clave y la contraseña solo están en memoria mientras la app está abierta. Se guarda la ruta del archivo, no su contenido ni la contraseña.
- **Imagen de firma y ajustes:** se guardan en tu equipo: una copia de la imagen, la posición de la firma, el identificador del certificado elegido, el idioma y si quieres sustituir el original.

El PDF firmado incluye tu certificado público, que normalmente contiene tu nombre y tu número de identificación. Quien reciba el PDF podrá verlos. Si firmas sin imagen, tu nombre tal como figura en el certificado también se lee en la página. Así funciona cualquier firma con certificado digital.

## Conexiones a Internet

Al comprobar tu certificado, el equipo puede conectarse a la autoridad que lo emitió para saber si está revocado o descargar certificados de su cadena. Esa consulta identifica el certificado, pero no incluye el documento. La trata la autoridad emisora según su propia política.

Al abrirse, la app consulta en GitHub si hay una versión nueva y, si la hay, la descarga. GitHub recibe tu dirección IP y el nombre de la app, como al visitar su web, y la trata según su propia política. No se envía nada sobre tus documentos ni tu certificado. Puedes desactivarlo con la línea `actualizar=no` en `ajustes.ini`. La versión de Microsoft Store no hace esta consulta.

## Cómo borrar tus datos

Pulsa **Quitar** para borrar la imagen de firma. Para borrar también los ajustes:

- **Microsoft Store:** desinstala la app.
- **Ejecutable de Windows:** elimina la carpeta `%APPDATA%\Rubrica`.
- **Linux:** elimina la carpeta `~/.config/Rubrica`.

Los PDF firmados y tus certificados no se borran.

## Contacto

Escribe al contacto de soporte que aparece en la ficha de la app en Microsoft Store.

---

# Privacy policy

Last updated: 22 December 2026

Rúbrica runs on your computer. It has no accounts, ads or analytics, and the developer receives none of your data.

## What data it uses

- **PDF documents:** read and signed on your computer. They are not sent to any server.
- **Digital certificate on Windows:** the app uses the certificates installed in Windows. It does not copy or save the private key. If a PIN is needed, Windows asks for it.
- **Digital certificate on Linux:** the app reads the `.p12` or `.pfx` file you choose. The key and the password stay in memory only while the app is open. The path of the file is saved, but not its contents or the password.
- **Signature image and settings:** saved on your computer: a copy of the image, the position of the signature, the identifier of the chosen certificate, the language, and whether to replace the original.

The signed PDF includes your public certificate, which usually contains your name and identification number. Anyone who receives the PDF can see them. If you sign without an image, your name as it appears in the certificate is also shown on the page. Every signature made with a digital certificate works this way.

## Internet connections

When checking your certificate, your computer may connect to the authority that issued it, to find out whether it has been revoked or to download certificates from its chain. That request identifies the certificate but does not include the document. The issuing authority handles it under its own policy.

When it opens, the app asks GitHub whether there is a new version and downloads it if so. GitHub receives your IP address and the name of the app, as when you visit its website, and handles them under its own policy. Nothing about your documents or your certificate is sent. You can turn this off with the line `actualizar=no` in `ajustes.ini`. The Microsoft Store version does not make this request.

## How to delete your data

Press **Remove** to delete the signature image. To delete the settings as well:

- **Microsoft Store:** uninstall the app.
- **Windows executable:** delete the `%APPDATA%\Rubrica` folder.
- **Linux:** delete the `~/.config/Rubrica` folder.

Signed PDFs and your certificates are not deleted.

## Contact

Write to the support contact shown on the app's Microsoft Store page.
