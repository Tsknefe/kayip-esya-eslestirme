using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

/// <summary>Deterministic item types inferred from categories and title phrases.</summary>
public static class CategoryCompatibility
{
    public sealed record Suggestion(
        string Code, string? Category, bool RequiresConfirmation, string Note);

    internal enum Evidence { Conflict, Known, Unknown }

    private sealed record Kind(string Id, string Group, string Label, string[] Aliases, params string[] Parents);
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
        new("guitar", "personal", "Gitar", ["gitar", "guitar"]),
        new("phone-case", "electronics", "Telefon Kılıfı",
            ["telefon kilif", "cep telefonu kilif", "telefon kapak", "telefon kapag",
             "iphone kilif", "phone case", "iphone case", "phone cover", "smartphone case"], "phone"),
        new("mousepad", "electronics", "Fare Altlığı",
            ["fare altlik", "fare altlig", "fare pedi", "mouse pad", "mousepad",
             "mause pad", "maus pad", "mouse mat", "mousemat"], "mouse"),
        new("laptop-bag", "personal", "Laptop Çantası",
            ["laptop canta", "bilgisayar canta", "dizustu bilgisayar canta", "laptop bag",
             "laptop sleeve", "notebook bag", "computer bag"], "computer", "bag"),
        new("charging-cable", "electronics", "Şarj Kablosu",
            ["sarj kablo", "telefon sarj kablo", "iphone sarj kablo", "usb kablo", "charging cable",
             "charge cable", "phone charging cable", "usb cable"], "charger", "phone"),
        new("headphone-case", "electronics", "Kulaklık Kutusu",
            ["kulaklik kutu", "kulaklik kilif", "kulaklig kutu", "kulaklig kilif",
             "headphone case", "headphones case", "earbud case", "airpods case", "earbuds case",
             "kulaklik sarj kutu", "earbud charging case"], "headphones"),
        new("camera-bag", "personal", "Kamera Çantası",
            ["kamera canta", "fotograf makinesi canta", "camera bag", "camera case"], "camera", "bag"),
        new("headphone-stand", "electronics", "Kulaklık Standı",
            ["kulaklik stand", "headphone stand", "headset stand"], "headphones"),
        new("headphone-pads", "electronics", "Kulaklık Pedi",
            ["kulaklik pedi", "kulaklik pedleri", "headphone pads", "ear pads"], "headphones"),
        new("keyboard-rest", "electronics", "Klavye Bilek Desteği",
            ["klavye bilek destek", "klavye bilek desteg", "keyboard wrist rest"], "keyboard"),
        new("card", "personal", "Kart", ["kart", "card"]),
        new("calculator", "electronics", "Hesap Makinesi", ["hesap makinesi", "hesap makinasi", "calculator", "scientific calculator"])
    ];

    // One item vocabulary for title matching and advisory vision classification.
    internal static string[] VisionCategories() =>
        KnownKinds.Select(kind => kind.Label).Append("Diğer").ToArray();

    internal static string? NormalizeVisionCategory(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string normalized = MatchingService.Normalize(value);
        if (normalized == "diger") return null;
        var exact = KnownKinds.FirstOrDefault(kind => MatchingService.Normalize(kind.Label) == normalized);
        if (exact is not null) return exact.Label;
        // Exact, curated whole-label aliases only; never infer from a sentence or title.
        var aliases = KnownKinds.Where(kind => kind.Aliases.Contains(normalized, StringComparer.Ordinal)).ToArray();
        return aliases.Length == 1 ? aliases[0].Label : null;
    }

    internal static string? VisionParentCategory(string? value)
    {
        var label = NormalizeVisionCategory(value);
        var kind = KnownKinds.FirstOrDefault(item => item.Label == label);
        if (kind is null) return null;
        return kind.Id switch
        {
            "book" or "notebook" or "pen" => "Kitap / Kırtasiye",
            "jacket" => "Giyim",
            _ => kind.Group == "electronics" ? "Elektronik" : "Kişisel Eşya"
        };
    }

    private sealed record Phrase(Kind Kind, string[] Words);
    private static readonly Phrase[] AllPhrases = KnownKinds
        .SelectMany(kind => kind.Aliases.Select(alias => new Phrase(kind, alias.Split(' ')))).ToArray();
    private static readonly Phrase[] AccessoryCompounds = AllPhrases
        .Where(phrase => phrase.Kind.Parents.Length > 0 && phrase.Words.Length > 1)
        .OrderByDescending(phrase => phrase.Words.Length).ToArray();
    private static readonly Dictionary<string, Phrase[]> Phrases = AllPhrases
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
        "lar", "ler", "lari", "leri", "larim", "lerim", "larimi", "lerimi", "imin", "umun", "mizin", "muzun", "s"
    };
    private static readonly string[] UnqualifiedAccessoryStems =
        ["kilif", "kutu", "kapak", "kapag", "kabi", "aski", "stand", "koruyucu", "kaplama", "kablo",
         "case", "cover", "holder", "sleeve", "pouch", "protector", "strap", "cable"];

    private static bool FormOf(string word, string stem) =>
        word.StartsWith(stem, StringComparison.Ordinal) && Suffixes.Contains(word[stem.Length..]);

    private static bool PhraseAt(string[] words, int index, string[] phrase) =>
        index + phrase.Length <= words.Length &&
        words.AsSpan(index, phrase.Length - 1).SequenceEqual(phrase.AsSpan(0, phrase.Length - 1)) &&
        FormOf(words[index + phrase.Length - 1], phrase[^1]);

    private static bool AccessoryCompoundAt(string[] words, int index, string[] phrase)
    {
        if (index + phrase.Length > words.Length) return false;
        for (int i = 0; i < phrase.Length; i++)
            if (!FormOf(words[index + i], phrase[i])) return false;
        return true;
    }

    private sealed record Title(string[] Terms, Kind? Kind, bool Ambiguous, bool UnqualifiedAccessory);

    private static Title ReadTitle(string? title)
    {
        string[] words = MatchingService.Normalize(title).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var kinds = new HashSet<Kind>();
        var terms = new List<string>(words.Length);
        bool unqualifiedAccessory = false;
        for (int i = 0; i < words.Length;)
        {
            // A compound consumes its qualifier before it can be classified as
            // another item, e.g. bilgisayar faresi or tablet bilgisayar.
            Phrase? phrase = FindPhrase(words, i);
            if (phrase is null)
            {
                string word = words[i++];
                unqualifiedAccessory |= UnqualifiedAccessoryStems.Any(stem => FormOf(word, stem));
                terms.Add(word);
                continue;
            }
            kinds.Add(phrase.Kind);
            terms.Add("item:" + phrase.Kind.Id);
            i += phrase.Words.Length;
        }
        return new(terms.ToArray(), kinds.Count == 1 ? kinds.First() : null,
            kinds.Count > 1, unqualifiedAccessory);
    }

    private static Phrase? FindPhrase(string[] words, int index)
    {
        if (Phrases.TryGetValue(words[index], out var phrases))
            foreach (var phrase in phrases)
                if (phrase.Words.Length > 1 && PhraseAt(words, index, phrase.Words))
                    return phrase;

        var accessory = AccessoryCompounds.FirstOrDefault(phrase => AccessoryCompoundAt(words, index, phrase.Words));
        if (accessory is not null) return accessory;

        if (phrases is not null)
            foreach (var phrase in phrases)
                if (phrase.Words.Length == 1) return phrase;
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
        return !title.UnqualifiedAccessory && title.Kind is { } kind && title.Terms.All(word => word == "item:" + kind.Id)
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

        // A shared accessory or smartwatch can be filed under electronics or
        // personal items. A parent category never changes the item's identity.
        bool sharedFlexibleKind = ka is not null && ka == kb &&
            (ka.Parents.Length > 0 || ka.Id == "smartwatch");
        bool groupConflict = ga is not null && gb is not null && ga != gb && !sharedFlexibleKind;
        bool unresolvedA = a.UnqualifiedAccessory && (ka is null || ka.Parents.Length == 0);
        bool unresolvedB = b.UnqualifiedAccessory && (kb is null || kb.Parents.Length == 0);
        bool accessoryConflict = unresolvedA != unresolvedB ||
            (unresolvedA && (ka is not null || kb is not null));
        bool conflict = accessoryConflict || a.Ambiguous || b.Ambiguous ||
            ContradictsCategory(ca.Kind, a.Kind) || ContradictsCategory(cb.Kind, b.Kind) ||
            groupConflict || (ka is null) != (kb is null) || (ka is not null && ka != kb);
        return (conflict ? Evidence.Conflict : ka is null ? Evidence.Unknown : Evidence.Known, a.Terms, b.Terms);
    }

    private static bool ContradictsCategory(Kind? category, Kind? title) =>
        category is not null && title is not null && category != title && !title.Parents.Contains(category.Id);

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
        if (detected.Ambiguous && !detected.UnqualifiedAccessory)
            return new("ambiguous", null, true,
                "Birden fazla eşya türü geçiyor. Kategoriyi kendiniz belirleyin.");
        return detected.UnqualifiedAccessory || detected.Kind is null
            ? new("unknown", null, true,
                "Başlıktan güvenilir kategori önerisi çıkarılamadı.")
            : new("suggestion", detected.Kind.Label, true,
                "Başlıkta eşya türü bulundu. Öneri kesin değildir; uygulamadan önce kontrol edin.");
    }
}
