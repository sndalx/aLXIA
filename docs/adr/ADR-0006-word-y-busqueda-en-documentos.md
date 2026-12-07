# ADR-0006 — La habilidad de ficheros lee Word y busca dentro de PDF, Excel y Word

- **Estado:** Propuesto
- **Fecha:** 2026-12-07
- **Decisores:** Alexander

## Contexto

El [ADR-0005](./ADR-0005-pdf-hojas-de-calculo-e-imagenes.md) dejó pendientes Word, la búsqueda
dentro de documentos y el OCR. Alexander pide meterlos. Word y la búsqueda no necesitan nada pesado;
el OCR sí (binarios nativos), así que se decide aparte.

Fuerzas en juego:

- En una carpeta real de mantenimiento buena parte de la información está en PDF, Excel y Word:
  `file_search` solo veía los ficheros de texto, así que un modelo no podía encontrar dónde se
  menciona un equipo sin abrir los documentos uno a uno.
- Criterio de Alexander: sin supuestos por defecto. La búsqueda entra en todos los formatos que sabe
  leer, sin que haya que pedirlo.
- Un modelo pequeño necesita saber dónde está cada coincidencia para ir a leerla después.

## Decisión

1. **Herramienta nueva `file_read_word`**, de lectura: el cuerpo de un `.docx` o `.docm` por
   **bloques** en orden de lectura (párrafos, elementos de lista y filas de tabla con las celdas
   separadas por ` | `), con continuación (`nextBlock`). Cada bloque trae el nombre de su estilo
   (`heading 1`, que Word guarda en inglés sea cual sea su idioma), para que el modelo vea la
   estructura. Con `headingsOnly` devuelve solo los títulos con su número de bloque, para ver el
   índice de un documento largo sin llenar el contexto (en la prueba con qwen4, leer un informe de
   611 bloques entero para sacar sus títulos llenó los 32k de contexto). Los párrafos vacíos no cuentan. Lee también el contenido de los controles de
   contenido. No lee encabezados, pies, notas ni comentarios, y no muestra el texto borrado con
   control de cambios.
2. **`file_search` busca también dentro de PDF, hojas de cálculo y Word.** Cada coincidencia dice
   dónde está con un único campo: `line` (texto), `page` (PDF), `cell` (`Hoja1!B12`, como lo
   escribe Excel) o `block` (Word, el mismo número que usa `file_read_word`).
3. **El formato se reconoce antes que el binario:** un PDF puede pasar por texto en la prueba de
   bytes nulos, así que la búsqueda mira primero la firma.
4. **Límite aparte para documentos:** `MaxSearchedDocumentBytes` (20 MB por defecto), porque la
   mayor parte de los bytes de un documento no son texto. El de texto sigue en 2 MB.
5. **La búsqueda cuenta lo que no pudo buscar:** `filesSkipped` suma los ficheros demasiado grandes,
   protegidos con contraseña o dañados. Un fichero que falla no corta la búsqueda.
6. **Biblioteca:** el SDK de Open XML (`DocumentFormat.OpenXml`, MIT, de Microsoft), solo en
   `aLX.IA.Files`.

## Alternativas consideradas

| Alternativa | Pros | Contras | Por qué no |
|-------------|------|---------|-----------|
| Leer el XML de Word a mano con `ZipArchive` | Sin dependencia | Hay que reimplementar tablas, controles de contenido y revisiones | El SDK es de Microsoft, MIT y ya resuelve esos casos |
| Devolver Word como texto continuo, como `file_read` | Más simple | Se pierden las tablas y los títulos; no hay forma estable de continuar | Los bloques numerados sirven a la vez para leer y para buscar |
| Un parámetro para activar la búsqueda en documentos | Búsquedas más rápidas por defecto | Supone por defecto que los documentos no importan | Va contra el criterio de no suponer qué contiene una carpeta |
| Un campo `location` de texto libre en cada coincidencia | Un solo campo | El modelo tiene que interpretar el texto para ir a leer | Campos separados se pasan directamente a la herramienta de lectura |
| Leer el `.doc` antiguo | Cubriría documentos viejos | No hay biblioteca libre y ligera para .NET | Se queda fuera; el error lo dice |

## Consecuencias

- **Positivas:** el modelo encuentra en qué página, celda o párrafo se menciona algo y va directo a
  leerlo.
- **Negativas / coste:** una dependencia más en la habilidad. Buscar en una carpeta con muchos PDF
  es bastante más lento que buscar en texto, porque cada PDF se analiza entero.
- **Riesgos y mitigaciones:** un documento malformado podría romper el lector: en la búsqueda se
  salta y se cuenta en `filesSkipped`; en la lectura devuelve `unreadable_file`. Los límites de
  ficheros, coincidencias y bytes acotan cada llamada.
- **Puertas que abre/cierra:** queda pendiente el OCR de PDF escaneados (decisión aparte, con
  dependencia nativa) y, con él, buscar en escaneos. Un `.docx` cifrado o un `.doc` antiguo se
  reconocen como fichero de Office binario y no se leen.

## Referencias

- [ADR-0003](./ADR-0003-modelo-de-seguridad-y-permisos.md) ·
  [ADR-0005](./ADR-0005-pdf-hojas-de-calculo-e-imagenes.md)
- [Open XML SDK](https://github.com/dotnet/Open-XML-SDK)
