# Política de privacidad de Rúbrica

Última actualización: 22 de diciembre de 2026

Rúbrica funciona en tu equipo. No tiene cuentas, publicidad ni analítica, y el desarrollador no recibe ningún dato tuyo.

## Qué datos usa

- **Documentos PDF:** se leen y se firman en tu equipo. No se envían a ningún servidor.
- **Certificado digital:** la app usa los certificados instalados en Windows. No copia ni guarda la clave privada. Si hace falta un PIN, lo pide Windows.
- **Imagen de firma y ajustes:** se guardan en tu equipo: una copia del PNG, la posición de la firma, el identificador del certificado elegido y si quieres sustituir el original.

El PDF firmado incluye tu certificado público, que normalmente contiene tu nombre y tu número de identificación. Quien reciba el PDF podrá verlos. Así funciona cualquier firma con certificado digital.

## Conexiones a Internet

Al comprobar tu certificado, Windows puede conectarse a la autoridad que lo emitió para saber si está revocado o descargar certificados de su cadena. Esa consulta identifica el certificado, pero no incluye el documento. La trata la autoridad emisora según su propia política.

## Cómo borrar tus datos

Pulsa **Quitar** para borrar la imagen de firma. Para borrar también los ajustes, desinstala la versión de Microsoft Store o elimina la carpeta `%APPDATA%\Rubrica` si usas el ejecutable. Los PDF firmados y tus certificados no se borran.

## Contacto

Escribe al contacto de soporte que aparece en la ficha de la app en Microsoft Store.
