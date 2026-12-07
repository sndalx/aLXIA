# ADR-0007 — Las páginas escaneadas de un PDF se leen con el modelo de visión

- **Estado:** Propuesto
- **Fecha:** 2026-12-07
- **Decisores:** Alexander

## Contexto

`file_read_pdf` no puede leer una página escaneada: no tiene capa de texto y se marca con
`hasText = false` ([ADR-0005](./ADR-0005-pdf-hojas-de-calculo-e-imagenes.md)). En una carpeta real
de mantenimiento abundan los escaneos: albaranes, partes firmados y manuales antiguos.

Fuerzas en juego:

- aLXIA correrá sobre todo en Linux, así que el OCR de Windows no sirve.
- Los modelos locales con visión (`qwen4:35b-a3b`, `gemma4:26b`, `qwen3.5`) y Claude ya leen
  imágenes, y la tubería ya sabe llevarles una (ADR-0005).
- Las imágenes grandes cuestan contexto y tiempo: hasta ahora se rechazaban por tamaño, y BMP no se
  aceptaba porque los proveedores no lo admiten.

## Decisión

1. **Herramienta nueva `file_view_pdf_page`**, de lectura: dibuja una página de un PDF como imagen
   PNG y se la entrega al modelo, igual que `file_view_image`. Una página por llamada. Sirve para
   escaneos, planos y tablas dibujadas. `file_read_pdf` remite a ella cuando una página no tiene
   texto.
2. **Biblioteca:** PDFtoImage (MIT), que usa PDFium (el motor de PDF de Chrome) y SkiaSharp, ambos
   con binarios nativos para Windows, Linux y macOS dentro del propio paquete NuGet. En Linux usa la
   variante de SkiaSharp sin dependencias del sistema, así que no hay nada que instalar con `apt`.
   Solo en `aLX.IA.Files`.
3. **Las imágenes se preparan antes de enviarlas** con la misma pieza:
   - Ningún lado pasa de `MaxImageDimension` (1568 px por defecto, el tamaño a partir del cual la
     API de Claude reduce por su cuenta). Las páginas de PDF se dibujan directamente a ese tamaño.
   - BMP se convierte a PNG. TIFF sigue fuera.
   - Una imagen que ya cumple se envía tal cual, byte a byte.
   - Si el PNG resultante pasa de `MaxImageBytes`, se prueba JPEG; si aún pasa, error.
   - `MaxImageFileBytes` (50 MB) limita el fichero que se abre para reducirlo.
4. **En sistemas sin binarios de PDFium** la herramienta devuelve `unsupported_platform`; el resto
   de la habilidad sigue funcionando.

## Alternativas consideradas

| Alternativa | Pros | Contras | Por qué no |
|-------------|------|---------|-----------|
| Tesseract | Texto buscable con cualquier modelo, también con `file_search` | En Linux hay que instalar `tesseract-ocr`, Leptonica y datos por idioma; el envoltorio .NET se lleva mal con las versiones de las distribuciones; flojo con fotos torcidas | Más peso y despliegue más frágil; elegido A por Alexander |
| OCR de Windows (`Windows.Media.Ocr`) | Sin dependencias | Solo Windows | aLXIA correrá en Linux |
| Varias páginas por llamada | Menos llamadas | Cada página ocupa mucho contexto; un modelo local con 32k se llena en pocas | Una por llamada mantiene el coste a la vista del modelo |
| ImageSharp para redimensionar | Puramente gestionado | Licencia comercial por encima de un umbral de ingresos | SkiaSharp ya viene con PDFtoImage y es MIT |

## Consecuencias

- **Positivas:** el modelo lee escaneos, planos y fotos grandes; BMP deja de ser un error.
- **Negativas / coste:** unos 10 MB de binarios nativos por plataforma en la publicación. Solo
  funciona con modelos con visión: con `gpt-oss` un escaneo sigue sin leerse. Cada página cuesta
  bastante tiempo de modelo local. `file_search` no busca en escaneos.
- **Riesgos y mitigaciones:** PDFium es código nativo que procesa ficheros que no controlamos: se
  usa la versión que publica el paquete y se actualiza con él; las excepciones se convierten en
  `unreadable_file`. El texto de una página escaneada puede intentar dar órdenes al modelo: es dato
  (ADR-0003).
- **Puertas que abre/cierra:** si hiciera falta buscar en escaneos, se puede añadir Tesseract más
  adelante sin tocar esta herramienta.

## Referencias

- [ADR-0003](./ADR-0003-modelo-de-seguridad-y-permisos.md) ·
  [ADR-0005](./ADR-0005-pdf-hojas-de-calculo-e-imagenes.md) ·
  [ADR-0006](./ADR-0006-word-y-busqueda-en-documentos.md)
- [PDFtoImage](https://github.com/sungaila/PDFtoImage) · [PDFium](https://pdfium.googlesource.com/pdfium/) ·
  [SkiaSharp](https://github.com/mono/SkiaSharp)
