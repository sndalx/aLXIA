using System.Net;
using System.Text;
using ClosedXML.Excel;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using SkiaSharp;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace aLX.IA.Eval;

/// <summary>
/// A small, made-up maintenance plant: the files every task reads, and a fake GMAO API. Built
/// fresh for each run, so the expected answers never drift.
/// </summary>
internal static class Fixture
{
    public static void CreatePlant(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        Directory.CreateDirectory(Path.Combine(root, "equipos"));
        Directory.CreateDirectory(Path.Combine(root, "informes"));
        Directory.CreateDirectory(Path.Combine(root, "fotos"));

        File.WriteAllText(
            Path.Combine(root, "README.md"),
            "# Planta de Boiro\n\nResponsable de mantenimiento: Lucía Otero.\nTurno de noche: Carlos Méndez.\n");

        File.WriteAllText(
            Path.Combine(root, "equipos", "bombas.csv"),
            "codigo,descripcion,horas\nBOMBA-01,Bomba de salmuera,1200\nBOMBA-07,Bomba de agua fría,8450\nBOMBA-12,Bomba centrífuga de salmuera,15300\n");

        File.WriteAllText(
            Path.Combine(root, "equipos", "compresores.md"),
            "# Compresores\n\n- COMP-1: sin incidencias.\n- COMP-3: fuga de aceite desde el 03/11/2026, pendiente de cambio de retén.\n");

        File.WriteAllBytes(
            Path.Combine(root, "informes", "inspeccion-2026-10.pdf"),
            TextPdf(
                ["Informe de inspeccion - octubre 2026", "Bombas: sin hallazgos relevantes."],
                ["Calderas", "La caldera CAL-2 supera los 180 C en el ensayo de carga."]));

        using (var workbook = new XLWorkbook())
        {
            var stock = workbook.AddWorksheet("Stock");
            stock.Cell(1, 1).Value = "Repuesto";
            stock.Cell(1, 2).Value = "Unidades";
            (string, int)[] items = [("Rodamiento 6309-2RS", 4), ("Junta tórica 120", 0), ("Correa SPA-1250", 7)];
            for (var i = 0; i < items.Length; i++)
            {
                stock.Cell(i + 2, 1).Value = items[i].Item1;
                stock.Cell(i + 2, 2).Value = items[i].Item2;
            }

            var orders = workbook.AddWorksheet("Pedidos");
            orders.Cell(1, 1).Value = "Pedido";
            orders.Cell(1, 2).Value = "Repuesto";
            orders.Cell(1, 3).Value = "Estado";
            orders.Cell(2, 1).Value = "PED-880";
            orders.Cell(2, 2).Value = "Correa SPA-1250";
            orders.Cell(2, 3).Value = "recibido";
            orders.Cell(3, 1).Value = "PED-881";
            orders.Cell(3, 2).Value = "Junta tórica 120";
            orders.Cell(3, 3).Value = "pendiente";
            workbook.SaveAs(Path.Combine(root, "informes", "repuestos.xlsx"));
        }

        CreateWord(Path.Combine(root, "informes", "procedimiento-engrase.docx"));

        File.WriteAllBytes(
            Path.Combine(root, "informes", "parte-escaneado.pdf"),
            ScannedPdf(
                "PARTE DE TRABAJO  N. OT-4471",
                "Equipo: BOMBA-12",
                "Avería: vibración en el acoplamiento",
                "Trabajo: cambio de rodamiento 6309-2RS",
                "Técnico: J. Pérez"));

        File.WriteAllBytes(
            Path.Combine(root, "fotos", "placa-motor.png"),
            TextImage(800, 300, ["MOTOR M-55", "Potencia 7,5 kW", "1450 rpm  400 V"]));
    }

    /// <summary>The fake GMAO API, answered in process.</summary>
    public static HttpMessageHandler GmaoApi() => new FakeApi();

    private static byte[] TextPdf(params string[][] pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var lines in pages)
        {
            var page = builder.AddPage(PageSize.A4);
            for (var i = 0; i < lines.Length; i++)
            {
                page.AddText(lines[i], 12, new PdfPoint(50, 780 - (i * 20)), font);
            }
        }

        return builder.Build();
    }

    private static byte[] ScannedPdf(params string[] lines)
    {
        using var data = Encode(TextBitmap(1240, 1754, lines, rotation: 1.0f, fontSize: 40), SKEncodedImageFormat.Jpeg, 80);
        var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A4).AddJpeg(data.ToArray(), new PdfRectangle(0, 0, 595, 842));
        return builder.Build();
    }

    private static byte[] TextImage(int width, int height, string[] lines)
    {
        using var data = Encode(TextBitmap(width, height, lines, rotation: 0, fontSize: 48), SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SKBitmap TextBitmap(int width, int height, string[] lines, float rotation, float fontSize)
    {
        var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(240, 238, 230));
        canvas.RotateDegrees(rotation);
        using var font = new SKFont(SKTypeface.Default, fontSize);
        using var paint = new SKPaint { Color = new SKColor(25, 25, 35), IsAntialias = true };
        for (var i = 0; i < lines.Length; i++)
        {
            canvas.DrawText(lines[i], 60, 100 + (i * fontSize * 1.8f), SKTextAlign.Left, font, paint);
        }

        return bitmap;
    }

    private static SKData Encode(SKBitmap bitmap, SKEncodedImageFormat format, int quality)
    {
        using (bitmap)
        using (var image = SKImage.FromBitmap(bitmap))
        {
            return image.Encode(format, quality);
        }
    }

    private static void CreateWord(string path)
    {
        using var document = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = document.AddMainDocumentPart();
        main.AddNewPart<StyleDefinitionsPart>().Styles = new W.Styles(
            new W.Style(new W.StyleName { Val = "Normal" }) { Type = W.StyleValues.Paragraph, StyleId = "Normal", Default = true },
            new W.Style(new W.StyleName { Val = "heading 1" }) { Type = W.StyleValues.Paragraph, StyleId = "Ttulo1" });

        main.Document = new W.Document(new W.Body(
            Paragraph("Engrase de bombas", "Ttulo1"),
            Paragraph("Este procedimiento aplica a todas las bombas de la planta."),
            Paragraph("Usar grasa EP2. No mezclar con grasas de base de litio-calcio."),
            Paragraph("Frecuencias", "Ttulo1"),
            new W.Table(
                Row("Equipo", "Frecuencia"),
                Row("BOMBA-01", "cada 2000 h"),
                Row("BOMBA-12", "cada 500 h"))));

        static W.Paragraph Paragraph(string text, string? style = null) => style is null
            ? new W.Paragraph(new W.Run(new W.Text(text)))
            : new W.Paragraph(new W.ParagraphProperties(new W.ParagraphStyleId { Val = style }), new W.Run(new W.Text(text)));

        static W.TableRow Row(params string[] cells) =>
            new([.. cells.Select(c => new W.TableCell(new W.Paragraph(new W.Run(new W.Text(c)))))]);
    }

    private sealed class FakeApi : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = request.RequestUri.Query;
            var (status, body) = (path, query) switch
            {
                ("/api/v1/equipos", _) => (HttpStatusCode.OK, """[{"codigo":"BOMBA-01"},{"codigo":"BOMBA-07"},{"codigo":"BOMBA-12"}]"""),
                ("/api/v1/equipos/BOMBA-12", _) => (HttpStatusCode.OK, """{"codigo":"BOMBA-12","estado":"averiada","ubicacion":"Línea 3","horas":15300}"""),
                ("/api/v1/equipos/BOMBA-07", _) => (HttpStatusCode.OK, """{"codigo":"BOMBA-07","estado":"en servicio","ubicacion":"Línea 1","horas":8450}"""),
                ("/api/v1/ordenes", var q) when q.Contains("equipo=BOMBA-12", StringComparison.OrdinalIgnoreCase) =>
                    (HttpStatusCode.OK, """[{"ot":"OT-4471","estado":"cerrada"},{"ot":"OT-4502","estado":"abierta","trabajo":"revisar alineación"},{"ot":"OT-4510","estado":"abierta","trabajo":"cambiar junta tórica 120"}]"""),
                ("/api/v1/ordenes", _) => (HttpStatusCode.BadRequest, """{"error":"falta el parámetro equipo, por ejemplo ordenes?equipo=BOMBA-12"}"""),
                ("/api/v1/", _) or ("/api/v1", _) => (HttpStatusCode.OK, """{"recursos":["equipos","equipos/{codigo}","ordenes?equipo={codigo}"]}"""),
                _ => (HttpStatusCode.NotFound, """{"error":"no existe"}"""),
            };

            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
