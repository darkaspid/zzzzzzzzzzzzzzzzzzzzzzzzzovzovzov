using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Content.Goobstation.Server.TTS;

/// <summary>
/// Turns a chat message into SSML the speech model can actually pronounce.
/// </summary>
public static class TTSTextProcessor
{
    private static readonly Regex Markup = new(@"(?<!\\)\[/?[a-zA-Z][^\]]*\]", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex Words = new(@"[\p{L}]+", RegexOptions.Compiled);
    private static readonly Regex Numbers = new(@"\d+", RegexOptions.Compiled);

    private static readonly Dictionary<string, string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        { "сб", "эс бэ" }, { "гсб", "гэ эс бэ" }, { "гп", "гэ пэ" }, { "смо", "эс эм о" },
        { "си", "эс и" }, { "гв", "гэ вэ" }, { "кпб", "ка пэ бэ" }, { "рнд", "эр эн дэ" },
        { "рд", "эр дэ" }, { "обр", "о бэ эр" }, { "осщ", "о эс ща" }, { "цк", "цэ ка" },
        { "аи", "а и" }, { "ии", "и и" }, { "кз", "ка зэ" }, { "тэг", "тэг" },
        { "nt", "эн тэ" }, { "hos", "хос" }, { "cmo", "эс эм о" }, { "ai", "эй ай" },
    };

    private static readonly (string From, string To)[] Translit =
    {
        ("shch", "щ"), ("sch", "щ"), ("yo", "ё"), ("zh", "ж"), ("kh", "х"), ("ts", "ц"), ("ch", "ч"),
        ("sh", "ш"), ("yu", "ю"), ("ya", "я"), ("th", "з"), ("ph", "ф"), ("ck", "к"), ("ee", "и"), ("oo", "у"),
        ("a", "а"), ("b", "б"), ("c", "к"), ("d", "д"), ("e", "е"), ("f", "ф"), ("g", "г"), ("h", "х"),
        ("i", "и"), ("j", "дж"), ("k", "к"), ("l", "л"), ("m", "м"), ("n", "н"), ("o", "о"), ("p", "п"),
        ("q", "к"), ("r", "р"), ("s", "с"), ("t", "т"), ("u", "у"), ("v", "в"), ("w", "в"), ("x", "кс"),
        ("y", "й"), ("z", "з"),
    };

    /// <summary>
    /// Cleans and normalizes a message. Returns an empty string if there is nothing to say.
    /// </summary>
    public static string Normalize(string message, int maxLength)
    {
        var text = Markup.Replace(message, " ").Replace("\\", "");
        text = Spaces.Replace(text, " ").Trim();

        if (maxLength > 0 && text.Length > maxLength)
        {
            var cut = text.LastIndexOf(' ', maxLength);
            text = text[..(cut > 0 ? cut : maxLength)];
        }

        text = Words.Replace(text, m =>
        {
            if (Abbreviations.TryGetValue(m.Value, out var full))
                return full;

            return m.Value.Any(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z')
                ? Transliterate(m.Value)
                : m.Value;
        });

        text = Numbers.Replace(text, m => $" {NumberToWords(m.Value)} ");
        text = Spaces.Replace(text, " ").Trim();

        if (!text.Any(char.IsLetter))
            return string.Empty;

        if (char.IsLetter(text[^1]))
            text += ".";

        return text;
    }

    private static string Transliterate(string word)
    {
        var result = word.ToLowerInvariant();
        foreach (var (from, to) in Translit)
        {
            result = result.Replace(from, to);
        }

        return result;
    }

    public static string NumberToWords(string digits)
    {
        // Codes, leading zeroes and huge numbers are read digit by digit.
        if (digits.Length > 9 || digits.Length > 1 && digits[0] == '0')
            return string.Join(" ", digits.Select(d => d == '0' ? "ноль" : Under1000(d - '0', false)));

        var value = int.Parse(digits);
        if (value == 0)
            return "ноль";

        var parts = new List<string>();
        var millions = value / 1_000_000;
        var thousands = value / 1000 % 1000;
        var rest = value % 1000;

        if (millions > 0)
            parts.Add($"{Under1000(millions, false)} {Plural(millions, "миллион", "миллиона", "миллионов")}");
        if (thousands > 0)
            parts.Add($"{Under1000(thousands, true)} {Plural(thousands, "тысяча", "тысячи", "тысяч")}");
        if (rest > 0)
            parts.Add(Under1000(rest, false));

        return string.Join(" ", parts);
    }

    private static string Under1000(int n, bool feminine)
    {
        string[] ones =
        {
            "", feminine ? "одна" : "один", feminine ? "две" : "два", "три", "четыре", "пять", "шесть", "семь",
            "восемь", "девять", "десять", "одиннадцать", "двенадцать", "тринадцать", "четырнадцать", "пятнадцать",
            "шестнадцать", "семнадцать", "восемнадцать", "девятнадцать",
        };
        string[] tens = { "", "", "двадцать", "тридцать", "сорок", "пятьдесят", "шестьдесят", "семьдесят", "восемьдесят", "девяносто" };
        string[] hundreds = { "", "сто", "двести", "триста", "четыреста", "пятьсот", "шестьсот", "семьсот", "восемьсот", "девятьсот" };

        var words = new List<string> { hundreds[n / 100] };
        var r = n % 100;
        if (r < 20)
            words.Add(ones[r]);
        else
        {
            words.Add(tens[r / 10]);
            words.Add(ones[r % 10]);
        }

        return string.Join(" ", words.Where(w => w.Length > 0));
    }

    private static string Plural(int n, string one, string few, string many)
    {
        if (n % 100 is >= 11 and <= 14)
            return many;

        return (n % 10) switch
        {
            1 => one,
            2 or 3 or 4 => few,
            _ => many,
        };
    }

    /// <summary>
    /// What a listener at the edge of whisper range gets: mostly mumbling, so TTS never leaks the message.
    /// </summary>
    public static string Mumble(string text, int seed)
    {
        var random = new Random(seed);
        var words = text.Split(' ').Select(w => random.NextDouble() < 0.15 ? w : "мм");
        return string.Join(" ", words) + "...";
    }

    /// <summary>
    /// Builds SSML: rate, pitch and pauses carry most of the "character state" feel.
    /// </summary>
    public static string ToSsml(string text, TTSEffects fx)
    {
        bool Has(TTSEffects flag) => (fx & flag) != 0;

        var rate = 0; // -2..2
        var pitch = 0; // -2..2

        if (Has(TTSEffects.Shouting)) { rate += 2; pitch += 2; }
        if (Has(TTSEffects.OnFire)) { rate += 2; pitch += 2; }
        if (Has(TTSEffects.Hot)) rate -= 1;
        if (Has(TTSEffects.Cold)) { pitch += 1; rate -= 1; }
        if (Has(TTSEffects.Drunk)) { rate -= 1; pitch -= 1; }
        if (Has(TTSEffects.Asleep)) { rate -= 2; pitch -= 2; }
        if (Has(TTSEffects.BloodLoss)) { rate -= 2; pitch -= 2; }
        if (Has(TTSEffects.Starving)) rate -= 2;
        if (Has(TTSEffects.Critical)) { rate = -2; pitch = -2; }
        if (Has(TTSEffects.Zombie)) { rate = -2; pitch = -2; }

        // Length of the gap inserted between words, and how often.
        var pause = 0;
        var every = 1;
        if (Has(TTSEffects.Wounded)) { pause = 300; every = 2; }
        if (Has(TTSEffects.Cold)) { pause = 220; every = 2; }
        if (Has(TTSEffects.BloodLoss)) { pause = 360; every = 2; }
        if (Has(TTSEffects.Exhausted)) { pause = 420; every = 2; }
        if (Has(TTSEffects.StaminaCrit)) { pause = 650; every = 1; }
        if (Has(TTSEffects.Suffocating)) { pause = 750; every = 1; }
        if (Has(TTSEffects.Critical)) { pause = 900; every = 1; }

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var body = new StringBuilder();
        for (var i = 0; i < words.Length; i++)
        {
            if (i > 0)
            {
                body.Append(' ');
                if (pause > 0 && i % every == 0)
                    body.Append($"<break time=\"{pause}ms\"/> ");
            }

            var word = words[i];

            // Shivering and dying voices trip over the first sound.
            if ((Has(TTSEffects.Cold) || Has(TTSEffects.Critical)) && i % 3 == 0 && word.Length > 2 && char.IsLetter(word[0]))
                word = $"{word[0]}-{word}";

            body.Append(word.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;"));
        }

        string[] rates = { "x-slow", "slow", "medium", "fast", "x-fast" };
        string[] pitches = { "x-low", "low", "medium", "high", "x-high" };

        return $"<speak><prosody rate=\"{rates[Math.Clamp(rate, -2, 2) + 2]}\" pitch=\"{pitches[Math.Clamp(pitch, -2, 2) + 2]}\">{body}</prosody></speak>";
    }
}
