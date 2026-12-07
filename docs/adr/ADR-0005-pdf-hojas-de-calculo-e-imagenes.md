# ADR-0005 — La habilidad de ficheros lee PDF, hojas de cálculo e imágenes

- **Estado:** Propuesto
- **Fecha:** 2026-12-07
- **Decisores:** Alexander

## Contexto

`aLX.IA.Files` solo leía texto. Alexander pide, antes de seguir con la base de datos, que el modelo
pueda leer lo básico de cualquier carpeta real: PDF, Excel e imágenes. Esto añade bibliotecas de
terceros a una habilidad y cambia el núcleo, porque una imagen no es un dato que se serialice a
JSON sino contenido que el modelo tiene que ver.

Fuerzas en juego:

- Tres de los modelos locales descargados ven imágenes (`qwen4:35b-a3b`, `gemma4:26b`,
  `qwen3.5`), según `ollama show`; `gpt-oss:20b` no.
- No todos los proveedores aceptan imágenes dentro del resultado de una herramienta, pero todos
  los modelos con visión las aceptan en un mensaje del usuario.
- Criterio de Alexander: ningún supuesto por defecto sobre qué contiene una carpeta. La extensión de
  un fichero tampoco es fiable.

## Decisión

1. **Tres herramientas nuevas**, todas de lectura:
   - `file_read_pdf`: texto por páginas, en orden de lectura, con continuación (`nextPage`). Una
     página sin capa de texto se marca con `hasText = false`.
   - `file_read_sheet`: lista de hojas y filas de una hoja como texto (fechas en ISO, números en
     cultura invariante), con continuación (`nextRow`). Lee `.xlsx`, `.xlsm`, `.xlsb` y `.xls`.
   - `file_view_image`: entrega al modelo una imagen PNG, JPEG, GIF o WebP.
2. **El formato se reconoce por el contenido** (firma de los primeros bytes y, en los zip de Office,
   por sus entradas), nunca por la extensión. Si se usa la herramienta equivocada, el error dice cuál
   es la buena.
3. **Bibliotecas:** PdfPig (Apache-2.0) para PDF y ExcelDataReader (MIT) para hojas de cálculo, solo
   en `aLX.IA.Files`. ClosedXML (MIT) solo en las pruebas, para crear libros de ejemplo.
4. **El núcleo deja pasar contenido multimedia.** Si una herramienta devuelve `DataContent` (o una
   lista de `AIContent` que lo incluya), la tubería no lo serializa: lo devuelve tal cual, con su
   propio límite `MaxMediaBytes` (5 MB por defecto, el límite por imagen de la API de Claude). La
   auditoría guarda tamaño y hash, nunca la imagen.
5. **El anfitrión lleva la imagen al modelo.** La consola mueve las imágenes del resultado de la
   herramienta a un mensaje de usuario inmediatamente después, solo en lo que envía al proveedor.
   Por MCP no hace falta: el SDK publica la imagen como bloque de imagen.
6. **Límites por llamada configurables:** `MaxPdfPages`, `MaxSheetRows`, `MaxImageBytes`, y el
   mismo `MaxReadBytes` de texto para PDF y hojas.

## Alternativas consideradas

| Alternativa | Pros | Contras | Por qué no |
|-------------|------|---------|-----------|
| Que `file_read` detecte el formato y lo convierta todo a texto | Una herramienta menos | Paginación distinta en cada formato; una imagen no es texto | Herramientas separadas son más claras para un modelo pequeño |
| ClosedXML o el SDK de OpenXML para leer Excel | Muy usados | No leen el `.xls` antiguo | ExcelDataReader lee los cuatro formatos |
| Redimensionar las imágenes antes de enviarlas | Menos tokens y menos memoria | Necesita una biblioteca gráfica: ImageSharp tiene licencia comercial por encima de un umbral, SkiaSharp trae binarios nativos | Se limita por tamaño; redimensionar se decide aparte si hace falta |
| Imagen dentro del resultado de la herramienta, sin moverla | Más fiel al protocolo | Depende de que cada proveedor lo admita | Moverla a un mensaje de usuario funciona con todos |
| OCR para PDF escaneados | Leería escaneos | Dependencia pesada (Tesseract) | Fuera de alcance; la página se marca sin texto |

## Consecuencias

- **Positivas:** el modelo lee los formatos más comunes de una carpeta real. Probado con
  `qwen4:35b-a3b`: describió una imagen de 2 MB y resumió las hojas y columnas de un Excel.
- **Negativas / coste:** dos dependencias nuevas en la habilidad. Las imágenes ocupan mucho
  contexto y se reenvían en cada turno de la misma conversación.
- **Riesgos y mitigaciones:** un PDF o un Excel malformado podría colgar o romper el lector: las
  excepciones del lector se convierten en `unreadable_file` y los límites de páginas, filas y bytes
  acotan cada llamada. El texto de un documento puede intentar dar órdenes al modelo: es dato, como
  cualquier otro resultado (ADR-0003).
- **Puertas que abre/cierra:** quedan pendientes Word (`.docx`), buscar dentro de PDF y Excel con
  `file_search`, OCR y ver páginas de PDF como imagen. Cada una se decide cuando haga falta.

## Referencias

- [ADR-0002](./ADR-0002-frontera-entre-nucleo-e-ia.md) ·
  [ADR-0003](./ADR-0003-modelo-de-seguridad-y-permisos.md) ·
  [ADR-0004](./ADR-0004-alcance-de-la-v1.md)
- [PdfPig](https://github.com/UglyToad/PdfPig) · [ExcelDataReader](https://github.com/ExcelDataReader/ExcelDataReader)
