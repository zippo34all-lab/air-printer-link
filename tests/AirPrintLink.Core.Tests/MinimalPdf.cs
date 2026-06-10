using System.Collections.Generic;
using System.Text;

namespace AirPrintLink.Core.Tests;

/// <summary>Generates a small but valid multi-page PDF (US Letter) for renderer tests.</summary>
public static class MinimalPdf
{
    public static byte[] Create(int pages = 1, string text = "AirPrint Link")
    {
        var bytes = new List<byte>();
        var offsets = new Dictionary<int, int>();
        void W(string s) => bytes.AddRange(Encoding.ASCII.GetBytes(s));
        void Obj(int n, string body) { offsets[n] = bytes.Count; W($"{n} 0 obj\n{body}\nendobj\n"); }

        W("%PDF-1.4\n");

        // Object numbering: 1=Catalog, 2=Pages, 3=Font; per page i: content=4+2i, page=5+2i.
        int totalObjs = 3 + 2 * pages;
        var kids = new StringBuilder();
        for (int i = 0; i < pages; i++) kids.Append($"{5 + 2 * i} 0 R ");

        Obj(1, "<< /Type /Catalog /Pages 2 0 R >>");
        Obj(2, $"<< /Type /Pages /Kids [ {kids.ToString().Trim()} ] /Count {pages} >>");
        Obj(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        for (int i = 0; i < pages; i++)
        {
            int contentObj = 4 + 2 * i, pageObj = 5 + 2 * i;
            var stream = $"BT /F1 24 Tf 72 700 Td ({text} - page {i + 1}) Tj ET";
            Obj(contentObj, $"<< /Length {stream.Length} >>\nstream\n{stream}\nendstream");
            Obj(pageObj, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] " +
                         $"/Resources << /Font << /F1 3 0 R >> >> /Contents {contentObj} 0 R >>");
        }

        int xrefStart = bytes.Count;
        W($"xref\n0 {totalObjs + 1}\n");
        W("0000000000 65535 f \n");
        for (int n = 1; n <= totalObjs; n++)
            W($"{offsets[n]:D10} 00000 n \n");
        W($"trailer\n<< /Size {totalObjs + 1} /Root 1 0 R >>\nstartxref\n{xrefStart}\n%%EOF");

        return bytes.ToArray();
    }
}
