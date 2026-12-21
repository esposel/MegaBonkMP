using UnityEngine;

namespace MegaBonkMP;

// Original pixel art. Build only the fixed labels and icons, never player names.
internal static class PanelArt
{
    static readonly Dictionary<string, Texture2D> textures = new();

    // Nine rows per letter. The low seven bits run from right to left.
    static readonly Dictionary<char, byte[]> letters = new()
    {
        ['A'] = new byte[] { 8,28,54,99,99,127,99,99,119 },
        ['B'] = new byte[] { 126,51,51,54,62,51,51,51,126 },
        ['C'] = new byte[] { 30,55,99,96,96,96,99,54,28 },
        ['D'] = new byte[] { 124,54,51,51,51,51,51,54,124 },
        ['E'] = new byte[] { 127,51,48,52,60,52,48,51,127 },
        ['F'] = new byte[] { 127,51,48,52,60,52,48,48,120 },
        ['G'] = new byte[] { 30,55,99,96,111,99,99,55,29 },
        ['H'] = new byte[] { 119,99,99,99,127,99,99,99,119 },
        ['I'] = new byte[] { 30,12,12,12,12,12,12,12,30 },
        ['J'] = new byte[] { 31,6,6,6,6,6,102,102,60 },
        ['K'] = new byte[] { 103,102,108,120,112,120,108,102,103 },
        ['L'] = new byte[] { 120,48,48,48,48,48,49,51,127 },
        ['M'] = new byte[] { 99,119,127,107,107,99,99,99,119 },
        ['N'] = new byte[] { 103,99,115,123,111,103,99,99,115 },
        ['O'] = new byte[] { 28,54,99,99,99,99,99,54,28 },
        ['P'] = new byte[] { 126,51,51,51,62,48,48,48,120 },
        ['R'] = new byte[] { 126,51,51,51,62,54,51,51,115 },
        ['S'] = new byte[] { 62,103,96,112,62,7,3,115,62 },
        ['T'] = new byte[] { 63,45,12,12,12,12,12,12,30 },
        ['U'] = new byte[] { 119,99,99,99,99,99,99,54,28 },
        ['V'] = new byte[] { 119,99,99,99,99,54,54,28,8 },
        ['Y'] = new byte[] { 119,99,99,54,28,12,12,12,30 }
    };

    internal static Texture2D Title(string text)
    {
        if (textures.TryGetValue(text, out var saved) && saved) return saved;
        int Advance(char c) => c is 'I' or ' ' ? 5 : 8;
        int width = text.Sum(Advance) + 2;
        var rows = Enumerable.Range(0, 12).Select(_ => new char[width]).ToArray();
        int cursor = 1;
        foreach (var c in text)
        {
            if (c != ' ')
            {
                var glyph = letters[c];
                for (int y = 0; y < glyph.Length; y++)
                for (int x = 0; x < 7; x++)
                {
                    if ((glyph[y] & (64 >> x)) == 0) continue;
                    int px = cursor + x - (c == 'I' ? 2 : 0);
                    rows[y + 1][px] = y < 6 ? 'w' : 's';
                    rows[y + 2][px + 1] = 'k';
                    rows[y + 3][px + 1] = 'k';
                }
            }
            cursor += Advance(c);
        }
        return Create(text, rows.Select(r => new string(r)).ToArray());
    }

    internal static Texture2D Icon(string name)
    {
        if (textures.TryGetValue(name, out var saved) && saved) return saved;
        return Create(name, name switch
        {
            "brazil" => new[] {
                "vvvvvvvvvvvvvvv", "vvvvvvvgvvvvvvv", "vvvvvgggggvvvvv",
                "vvvgggaaagggvvv", "vggggwwaaaggggv", "vggggaawwwggggv",
                "vvvgggaaagggvvv", "vvvvvgggggvvvvv", "vvvvvvvgvvvvvvv", "vvvvvvvvvvvvvvv"
            },
            "swords" => new[] {
                "kkk..........kkk", "kwwk........kwwk", "kwswk......kwswk", ".kwssk....ksswk.",
                "..kwssk..ksswk..", "...kwsskksswk...", "....kwssswk.....", ".....kwwssk.....",
                "...k.ksswssk.k..", "..kgksswkwswkgk.", "...kgwwk.kwwgk..", "....kggk.kggk...",
                "...kbkkgkgkkbk..", "..kbk..k.k..kbk.", ".kgk.........kgk", ".kk...........kk"
            },
            "chest" => new[] {
                "..kkkkkkkkkk..", ".kgybbbbbbgyk.", "kgyrryyyyrrygk", "kgybbbbbbbbygk",
                "kyybbbbbbbbyyk", "kkkkkggggkkkkk", "kyyyygwwgyyyyk", "kybbbgkkgbbbyk",
                "kybrbyggybrbyk", "kybbbbbbbbbbyk", "kgyyyyyyyyyygk", ".kkkkkkkkkkkk."
            },
            "party" => new[] {
                "...kkkk.......", "..kwwwwk.kkk..", ".kwwwwsskwwsk.", ".kwwwssskwssk.",
                ".kwwssssksssk.", "..kssssk.kkk..", "...kkkk..sssk.", "..kggggkkssssk",
                ".kgyyyygkbbbyk", "kgyyyyyygkbbbk", "kyyyyyyyykkkkk", "kkkkkkkkkk...."
            },
            "tick" => new[] {
                ".........kk", "........kgk", ".......kggk", "......kggk.", ".kk..kggk..",
                "kggkkggk...", "kgggggk....", ".kgggk.....", "..kgk......", "...k......."
            },
            "rivet" => new[] {
                ".kkkkkk.", "kwwwsssk", "kwswwwdk", "kwskksdk",
                "ksskdsdk", "ksdssddk", "kdddddbk", ".kkkkkk."
            },
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        });
    }

    static Texture2D Create(string key, string[] rows)
    {
        int w = rows[0].Length, h = rows.Length;
        var pixels = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            pixels[(h - y - 1) * w + x] = rows[y][x] switch
            {
                'k' => new Color32(13, 12, 14, 255),
                'w' => new Color32(255, 254, 242, 255),
                's' => new Color32(203, 205, 199, 255),
                'd' => new Color32(105, 98, 94, 255),
                'g' => new Color32(255, 226, 47, 255),
                'y' => new Color32(229, 153, 34, 255),
                'b' => new Color32(119, 58, 28, 255),
                'r' => new Color32(183, 82, 30, 255),
                'v' => new Color32(0, 156, 75, 255),
                'a' => new Color32(0, 39, 118, 255),
                _ => default
            };
        var texture = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        textures[key] = texture;
        return texture;
    }

    internal static void Dispose()
    {
        foreach (var texture in textures.Values) if (texture) UnityEngine.Object.Destroy(texture);
        textures.Clear();
    }
}
