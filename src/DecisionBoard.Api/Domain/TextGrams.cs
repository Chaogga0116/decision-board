using System.Text;
using System.Text.RegularExpressions;

namespace DecisionBoard.Api.Domain;

public static class TextGrams
{
    public static string[] Split(string text)
    {
        var result = new List<string>();
        var part = new List<string>();
        var previousKind = 0;
        void Flush()
        {
            if (previousKind == 1) result.Add(string.Concat(part).ToLowerInvariant());
            else if (part.Count == 1) result.Add(part[0]);
            else for (var i = 0; i < part.Count - 1; i++) result.Add(part[i] + part[i + 1]);
            part.Clear();
        }
        foreach (var rune in text.EnumerateRunes())
        {
            var codePoint = rune.Value;
            var kind = ClassifyCharacter(codePoint);
            if (kind != previousKind || kind == 0) Flush();
            if (kind != 0) part.Add(rune.ToString());
            previousKind = kind;
        }
        Flush();
        return result
            .Distinct()
            .ToArray();
    }

    public static string[] Question(string text) => Split(Regex.Replace(text,
            "為什麼|為什|什麼|怎麼|可以|是否|請問|當初|多少|哪裡|現在|我們|嗎|呢", " "));

    private static int ClassifyCharacter(int codePoint) => codePoint switch
    {
        >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or
        >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x323AF => 2,
        >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' => 1,
        _ => 0
    };
}
