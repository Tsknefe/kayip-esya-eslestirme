using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

/// <summary>Deterministic item types inferred from categories and title phrases.</summary>
public static class CategoryCompatibility
{
    public sealed record Suggestion(
        string Code, string? Category, bool RequiresConfirmation, string Note);

    internal enum Evidence { Conflict, Known, Unknown }

    private sealed record Kind(string Id, string Group, string Label, string[] Aliases);
    private static readonly Kind[] KnownKinds =
    [
        new("headphones", "electronics", "Kulaklık", ["kulaklik", "kulaklig", "headphone", "headphones", "earphone", "earphones", "earbud", "earbuds", "headset", "airpods"]),
        new("phone", "electronics", "Telefon", ["telefon", "cep telefonu", "akilli telefon", "phone", "mobile phone", "cell phone", "smartphone", "iphone"]),
        new("computer", "electronics", "Bilgisayar", ["bilgisayar", "dizustu bilgisayar", "laptop", "notebook", "notebook computer", "macbook", "computer", "desktop computer"]),
        new("tablet", "electronics", "Tablet", ["tablet", "tablet bilgisayar", "ipad"]),
        new("mouse", "electronics", "Fare", ["fare", "bilgisayar faresi", "computer mouse", "mouse", "maus", "mause", "mice"]),
        new("keyboard", "electronics", "Klavye", ["klavye", "bilgisayar klavyesi", "computer keyboard", "keyboard"]),
        new("monitor", "electronics", "Monitör", ["monitor", "bilgisayar monitoru", "computer monitor"]),
        new("camera", "electronics", "Fotoğraf Makinesi", ["fotograf makinesi", "kamera", "camera", "digital camera"]),
        new("charger", "electronics", "Şarj Cihazı", ["sarj cihazi", "sarj aleti", "charger", "power adapter", "telefon sarj cihazi", "telefon sarj aleti", "phone charger", "laptop charger"]),
        new("powerbank", "electronics", "Powerbank", ["powerbank", "power bank", "tasinabilir sarj cihazi"]),
        new("storage", "electronics", "USB Bellek", ["usb bellek", "usb belleg", "flash bellek", "flash belleg", "flash drive", "usb drive", "thumb drive"]),
        new("speaker", "electronics", "Hoparlör", ["hoparlor", "speaker", "bluetooth speaker"]),
        new("watch", "personal", "Saat", ["saat", "kol saati", "wristwatch", "watch"]),
        new("smartwatch", "electronics", "Akıllı Saat", ["akilli saat", "smart watch", "smartwatch"]),
        new("wallet", "personal", "Cüzdan", ["cuzdan", "wallet", "billfold"]),
        new("keys", "personal", "Anahtar", ["anahtar", "key", "keys", "key fob"]),
        new("bag", "personal", "Çanta", ["canta", "sirt cantasi", "el cantasi", "bag", "backpack", "handbag", "rucksack"]),
        new("glasses", "personal", "Gözlük", ["gozluk", "gozlug", "gunes gozlugu", "glasses", "eyeglasses", "sunglasses"]),
        new("umbrella", "personal", "Şemsiye", ["semsiye", "umbrella"]),
        new("bottle", "personal", "Matara", ["matara", "su sisesi", "water bottle"]),
        new("thermos", "personal", "Termos", ["termos", "thermos", "vacuum flask"]),
        new("pen", "personal", "Kalem", ["kalem", "tukenmez kalem", "pen", "pencil"]),
        new("book", "personal", "Kitap", ["kitap", "kitab", "book", "textbook"]),
        new("notebook", "personal", "Defter", ["defter", "not defteri", "paper notebook", "notepad", "exercise book"]),
        new("badge", "personal", "Kimlik Kartı", ["kimlik karti", "ogrenci karti", "student id", "id card"]),
        new("jacket", "personal", "Mont", ["mont", "ceket", "jacket", "coat"]),
        new("guitar", "personal", "Gitar", ["gitar", "guitar"])
    ];

    private sealed record Phrase(Kind Kind, string[] Words);
    private static readonly Dictionary<string, Phrase[]> Phrases = KnownKinds
        .SelectMany(kind => kind.Aliases.Select(alias => new Phrase(kind, alias.Split(' '))))
        .GroupBy(phrase => phrase.Words[0], StringComparer.Ordinal)
        .ToDictionary(group => group.Key,
            group => group.OrderByDescending(phrase => phrase.Words.Length).ToArray(),
            StringComparer.Ordinal);
    private static readonly HashSet<string> Suffixes = new(StringComparer.Ordinal)
    {
        "", "i", "u", "a", "e", "si", "su", "yi", "yu", "ya", "ye",
        "im", "um", "m", "in", "un", "n", "ini", "unu", "ni", "nu", "ina", "una",
        "imi", "umu", "mi", "mu", "ima", "uma", "miz", "imiz", "umuz", "imizi", "umuzu",
        "da", "de", "ta", "te", "dan", "den", "tan", "ten", "na", "ne",
        "sini", "sunu", "sina", "suna", "nda", "nde", "ndan", "nden", "sinda", "sinde", "sindan", "sinden", "mden", "mdan", "sim", "sum", "nin", "nun",
        "lar", "ler", "lari", "leri", "larim", "lerim", "larimi", "lerimi", "s"
    };
    private static readonly string[] AccessoryStems =
        ["kilif", "kutu", "kapak", "kapag", "kabi", "aski", "stand", "koruyucu", "kaplama", "kablo",
         "case", "cases", "cover", "covers", "holder", "sleeve", "pouch", "protector", "strap",
         "mousepad", "mousepads"];
    private static readonly string[][] AccessoryPhrases =
    [
        ["mouse", "pad"], ["mouse", "pads"], ["fare", "altlig"], ["fare", "altlik"], ["fare", "pedi"],
        ["laptop", "cantasi"], ["bilgisayar", "cantasi"], ["laptop", "bag"],
        ["camera", "bag"], ["kamera", "cantasi"], ["kulaklik", "pedleri"], ["keyboard", "wrist", "rest"],
        ["charging", "cable"], ["usb", "cable"], ["replacement", "cable"]
    ];

    private static bool FormOf(string word, string stem) =>
        word.StartsWith(stem, StringComparison.Ordinal) && Suffixes.Contains(word[stem.Length..]);

    private static bool PhraseAt(string[] words, int index, string[] phrase) =>
        index + phrase.Length <= words.Length &&
        words.AsSpan(index, phrase.Length - 1).SequenceEqual(phrase.AsSpan(0, phrase.Length - 1)) &&
        FormOf(words[index + phrase.Length - 1], phrase[^1]);

    private static bool IsAccessory(string[] words)
    {
        for (int i = 0; i < words.Length; i++)
            if (AccessoryStems.Any(stem => FormOf(words[i], stem)) ||
                AccessoryPhrases.Any(phrase => PhraseAt(words, i, phrase)))
                return true;
        return false;
    }

    private sealed record Title(string[] Terms, Kind? Kind, bool Ambiguous, bool Accessory);

    private static Title ReadTitle(string? title)
    {
        string[] words = MatchingService.Normalize(title).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var kinds = new HashSet<Kind>();
        var terms = new List<string>(words.Length);
        for (int i = 0; i < words.Length;)
        {
            // A compound consumes its qualifier before it can be classified as
            // another item, e.g. bilgisayar faresi or tablet bilgisayar.
            Phrase? phrase = FindPhrase(words, i);
            if (phrase is null)
            {
                terms.Add(words[i++]);
                continue;
            }
            kinds.Add(phrase.Kind);
            terms.Add("item:" + phrase.Kind.Id);
            i += phrase.Words.Length;
        }
        return new(terms.ToArray(), kinds.Count == 1 ? kinds.First() : null,
            kinds.Count > 1, IsAccessory(words));
    }

    private static Phrase? FindPhrase(string[] words, int index)
    {
        if (Phrases.TryGetValue(words[index], out var phrases))
            foreach (var phrase in phrases)
                if (PhraseAt(words, index, phrase.Words))
                    return phrase;
        // Exact spellings and whole phrases beat single-word suffix interpretations.
        foreach (var kind in KnownKinds)
            if (kind.Aliases.Any(alias => !alias.Contains(' ') && FormOf(words[index], alias)))
                return new(kind, [words[index]]);
        return null;
    }

    private static (string? Group, Kind? Kind) ReadCategory(string? category)
    {
        string label = MatchingService.Normalize(category);
        if (label is "elektronik" or "elektronik esya" or "elektronik cihaz" or "elektronik cihazlar" or "electronics")
            return ("electronics", null);
        if (label is "kisisel esya" or "kisisel esyalar" or "personal items" or "personal belongings")
            return ("personal", null);
        var title = ReadTitle(label);
        return !title.Accessory && title.Kind is { } kind && title.Terms.All(word => word == "item:" + kind.Id)
            ? (kind.Group, kind) : (null, null);
    }

    internal static (Evidence Type, string[] LeftTitle, string[] RightTitle) Compare(
        string? categoryA, string? titleA, string? categoryB, string? titleB)
    {
        var a = ReadTitle(titleA);
        var b = ReadTitle(titleB);
        var ca = ReadCategory(categoryA);
        var cb = ReadCategory(categoryB);
        var ka = a.Kind ?? ca.Kind;
        var kb = b.Kind ?? cb.Kind;
        string? ga = ca.Group ?? ka?.Group;
        string? gb = cb.Group ?? kb?.Group;

        // Smartwatches are regularly filed under personal items as well as electronics.
        bool groupConflict = ga is not null && gb is not null && ga != gb &&
            (ka?.Id != "smartwatch" || kb?.Id != "smartwatch");
        bool conflict = a.Accessory || b.Accessory || a.Ambiguous || b.Ambiguous ||
            (ca.Kind is not null && a.Kind is not null && ca.Kind != a.Kind) ||
            (cb.Kind is not null && b.Kind is not null && cb.Kind != b.Kind) ||
            groupConflict || (ka is null) != (kb is null) || (ka is not null && ka != kb);
        return (conflict ? Evidence.Conflict : ka is null ? Evidence.Unknown : Evidence.Known, a.Terms, b.Terms);
    }

    public static bool AreCompatible(ItemReport left, ItemReport right) =>
        MatchingService.HasItemEvidence(left, right);

    public static bool AreCompatible(string? categoryA, string? titleA, string? categoryB, string? titleB)
    {
        var (type, left, right) = Compare(categoryA, titleA, categoryB, titleB);
        return (type == Evidence.Known ||
                (type == Evidence.Unknown && MatchingService.HasUnknownEvidence(left, right, [], []))) &&
            !MatchingService.ConflictingModelCodes(left, right);
    }

    public static Suggestion SuggestFromTitle(string? title)
    {
        var detected = ReadTitle(title);
        if (detected.Ambiguous && !detected.Accessory)
            return new("ambiguous", null, true,
                "Birden fazla eşya türü geçiyor. Kategoriyi kendiniz belirleyin.");
        return detected.Accessory || detected.Kind is null
            ? new("unknown", null, true,
                "Başlıktan güvenilir kategori önerisi çıkarılamadı.")
            : new("suggestion", detected.Kind.Label, true,
                "Başlıkta eşya türü bulundu. Öneri kesin değildir; uygulamadan önce kontrol edin.");
    }
}
