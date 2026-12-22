# Rúbrica

Firma PDF con tu certificado digital en Windows. Un solo `.exe`, sin instalador ni Java.

- Firma PAdES (perfil B-B, SHA-256) con certificados RSA o ECC del almacén de Windows.
- Coloca un PNG como firma visible. La transparencia se conserva y no se añade fondo, borde ni texto.
- Sustituye el original con el mismo nombre, o guarda una copia `_firmado`.
- Conserva las firmas anteriores del documento.
- Comprueba la firma antes de tocar el original.

## Uso

1. Arrastra un PDF a la ventana.
2. Elige el certificado y, si quieres, un PNG.
3. Ve a la página donde quieres firmar y arrastra la firma a su sitio.
4. Pulsa **Firmar**.

Con el teclado: `Ctrl+O` abre, `RePág` y `AvPág` cambian de página, las flechas mueven la firma y `+` / `-` cambian su tamaño.

## Validez

La validez legal depende del certificado, no de la imagen. La app indica si es cualificado (eIDAS).
Puedes comprobar un PDF firmado en [VALIDe](https://valide.redsara.es).

No añade sello de tiempo ni firma PDF cifrados. No sustituye a AutoFirma en las webs que la abren desde el navegador.

## Privacidad

Los documentos no salen del equipo. Al firmar, Windows puede consultar al emisor si el certificado está revocado.
Los ajustes y el PNG se guardan en `%APPDATA%\Rubrica`.

## Descarga

Descarga `Rubrica.exe` solo desde la sección **Releases** de este repositorio. Cada versión incluye su SHA-256; compruébalo con:

```powershell
Get-FileHash Rubrica.exe
```

Este repositorio es solo para descargar la app y consultar su código. No acepta contribuciones.

## Compilar

Requiere Windows 10 u 11 de 64 bits y el SDK de .NET 8. El ejecutable usa .NET Framework 4.8, incluido en Windows.

```powershell
dotnet build src -c Release -o build
```

El resultado es `build\Rubrica.exe`. Las DLL que aparecen al lado no hacen falta.

## Licencia

[AGPL-3.0](LICENSE.md), exigida por iTextSharp 5. Las licencias de las bibliotecas incluidas están en [THIRD-PARTY.md](THIRD-PARTY.md).
