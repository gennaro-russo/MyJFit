using System.Globalization;
using System.Text;
using MyJFit.Core.Store;

namespace MyJFit.Core.Nutrition;

/// <summary>Sezioni del catalogo dei prodotti pronti.</summary>
public enum ReadyGroup { Panini, Pollo, Contorni, Bevande, Dolci, Salse }

/// <summary>Una quantità tipica da scegliere con un tocco: «0,4 L» (400 ml) per le bevande, «6 pezzi» per i nuggets.</summary>
public sealed record ReadySize(string Label, double Amount);

/// <summary>
/// Un prodotto pronto di una catena con i valori dichiarati dalla catena.
/// I valori sono per 100 g (o 100 ml); per i prodotti a pezzi sono ricavati da quelli dichiarati per porzione,
/// così un pezzo torna esattamente come sul sito.
/// </summary>
public sealed class ReadyItem
{
    public required string Key { get; init; }
    public required string Chain { get; init; }
    public required string Name { get; init; }
    public required ReadyGroup Group { get; init; }
    /// <summary>Nome breve per le scelte del menu («Insalata verde», «Ice Tea Pesca Zero»).</summary>
    public string? Short { get; init; }
    /// <summary>Valori per 100 ml e quantità in ml.</summary>
    public bool Liquid { get; init; }
    public double Kcal { get; init; }
    public double Protein { get; init; }
    public double Carbs { get; init; }
    public double Sugars { get; init; }
    public double Fat { get; init; }
    public double Fiber { get; init; }
    /// <summary>Unità a pezzi (panino, porzione, pezzo, bustina) e quanto pesa un pezzo.</summary>
    public string? Piece { get; init; }
    public double? PieceGrams { get; init; }
    /// <summary>Scelte rapide: in pezzi per i prodotti a pezzi, in ml per le bevande.</summary>
    public IReadOnlyList<ReadySize> Sizes { get; init; } = Array.Empty<ReadySize>();
    public int DefaultSize { get; init; }
    /// <summary>Altre parole con cui si trova cercando.</summary>
    public string? Words { get; init; }
    public string? Note { get; init; }
    /// <summary>Se può essere il pezzo forte di un menu: quanti pezzi ci vanno (1 panino, 6 nuggets).</summary>
    public double? MenuAmount { get; init; }
    /// <summary>Nome nel menu, se diverso (Chicken McNuggets x6).</summary>
    public string? MenuName { get; init; }

    public string Unit => Liquid ? "ml" : "g";
    public double DefaultAmount => Sizes.Count > 0 ? Sizes[Math.Clamp(DefaultSize, 0, Sizes.Count - 1)].Amount : Piece is null ? 100 : 1;
    /// <summary>Grammi (o ml) di una quantità data in pezzi, o già in grammi per i prodotti senza pezzi.</summary>
    public double GramsOf(double amount) => Piece is null ? amount : amount * (PieceGrams ?? 1);
    public Nutrients Of(double amount) => NutritionMath.Of(ToFood(), GramsOf(amount));
    public string Source => $"{Chain} Italia, valori dichiarati ({ReadyCatalog.Checked})";

    public Food ToFood() => new()
    {
        Name = Name, Brand = Chain, Liquid = Liquid,
        Kcal = Kcal, Protein = Protein, Carbs = Carbs, Sugars = Sugars, Fat = Fat, Fiber = Fiber,
        PieceName = Piece, PieceGrams = PieceGrams, Source = Source, Catalog = Key, Note = Note,
    };
}

/// <summary>Formato di un menu: con quale contorno e quanta bevanda.</summary>
public sealed record ReadyMenuSize(string Name, double DrinkMl, string SideKey, IReadOnlyList<string> Sides)
{
    public string DrinkLabel => (DrinkMl / 1000).ToString("0.0#", CultureInfo.GetCultureInfo("it-IT")) + " L";
}

/// <summary>
/// Catalogo dei prodotti pronti: per ora McDonald's Italia, con i valori nutrizionali pubblicati su mcdonalds.it
/// (ricette standard, senza modifiche). Per i panini il sito dà i valori per porzione e per 100 g:
/// il peso della porzione è il loro rapporto.
/// </summary>
public static class ReadyCatalog
{
    public const string McDonalds = "McDonald's";
    /// <summary>Quando sono stati controllati i valori sul sito della catena.</summary>
    public const string Checked = "dicembre 2026";

    static readonly ReadySize[] Glass = { new("0,25 L", 250), new("0,4 L", 400), new("0,5 L", 500) };

    public static readonly IReadOnlyList<ReadyItem> All = Build();
    static readonly Dictionary<string, ReadyItem> ByKey = All.ToDictionary(i => i.Key);
    static readonly Dictionary<string, string> Hay = All.ToDictionary(i => i.Key, i => Norm($"{i.Name} {i.Chain} {i.Words} {GroupWords(i.Group)}"));

    public static readonly IReadOnlyList<ReadyMenuSize> MenuSizes = new[]
    {
        new ReadyMenuSize("Small", 400, "mcd-patatine-medie",
            new[] { "mcd-patatine-medie", "mcd-insalata-verde", "mcd-ricche-cheddar", "mcd-ricche-cheesebacon" }),
        new ReadyMenuSize("Large", 500, "mcd-patatine-grandi",
            new[] { "mcd-patatine-grandi", "mcd-ricche-cheddar", "mcd-ricche-cheesebacon" }),
    };

    public static readonly IReadOnlyList<string> MenuDrinks = new[]
    {
        "mcd-acqua", "mcd-coca-cola", "mcd-coca-cola-zero", "mcd-fanta", "mcd-sprite-zero",
        "mcd-lipton-pesca-zero", "mcd-lipton-limone-zero", "mcd-tropicana",
    };

    public static readonly IReadOnlyList<string> MenuSauces = new[] { "mcd-ketchup", "mcd-maionese", "mcd-salsa-barbecue", "mcd-salsa-agrodolce" };

    public static ReadyItem Get(string key) => ByKey[key];
    public static ReadyItem? Find(string? key) => key is not null && ByKey.TryGetValue(key, out var i) ? i : null;

    public static string GroupName(ReadyGroup g) => g switch
    {
        ReadyGroup.Panini => "Panini",
        ReadyGroup.Pollo => "Pollo",
        ReadyGroup.Contorni => "Patatine e contorni",
        ReadyGroup.Bevande => "Bevande",
        ReadyGroup.Dolci => "Gelati e dolci",
        _ => "Salse",
    };

    static string GroupWords(ReadyGroup g) => g switch
    {
        ReadyGroup.Panini => "panino panini burger",
        ReadyGroup.Pollo => "pollo",
        ReadyGroup.Contorni => "contorno contorni",
        ReadyGroup.Bevande => "bevanda bevande bibita bibite",
        ReadyGroup.Dolci => "dolce dolci dessert",
        _ => "salsa salse",
    };

    /// <summary>
    /// Ricerca nel catalogo: menu (panini e nuggets da comporre in menu) e prodotti.
    /// «menu» (o «menù») nella ricerca mostra solo i menu.
    /// </summary>
    public static (List<ReadyItem> Menus, List<ReadyItem> Items) Search(string? query)
    {
        var tokens = Norm(query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var wantsMenu = tokens.RemoveAll(t => t is "menu" or "menus" or "mcmenu") > 0;
        bool Match(ReadyItem i) => tokens.All(t => Hay[i.Key].Contains(t, StringComparison.Ordinal));
        var menus = All.Where(i => i.MenuAmount is not null && Match(i)).ToList();
        var items = wantsMenu ? new List<ReadyItem>() : All.Where(Match).ToList();
        return (menus, items);
    }

    /// <summary>Minuscole, senza accenti né simboli: «Menù», «McDonald's» → «menu», «mcdonald s».</summary>
    public static string Norm(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// L'alimento del catalogo tra i tuoi: se l'hai già usato è quello (anche se l'avevi tolto dall'elenco, o corretto),
    /// altrimenti viene salvato ora.
    /// </summary>
    public static Food EnsureFood(DataStore store, ReadyItem item)
    {
        var existing = store.GetFoods(includeArchived: true).FirstOrDefault(f => f.Catalog == item.Key);
        if (existing is not null)
        {
            if (existing.Archived)
            {
                existing.Archived = false;
                store.SaveFood(existing);
            }
            return existing;
        }
        var food = item.ToFood();
        store.SaveFood(food);
        return food;
    }

    /// <summary>La quantità per il diario: a pezzi se il prodotto si conta a pezzi, altrimenti in grammi o ml.</summary>
    public static Portion PortionOf(Food food, ReadyItem item, double amount) =>
        item.Piece is not null && food.PieceName is not null && food.PieceGrams is > 0
            ? new Portion(food.Id, NutritionMath.GramsFor(food, amount), amount)
            : new Portion(food.Id, item.GramsOf(amount));

    public static string MenuTitle(ReadyItem main, ReadyMenuSize size) => $"{main.MenuName ?? main.Name} Menu {size.Name}";

    /// <summary>Quanta bevanda: quella del formato, tranne le bottigliette che hanno la loro misura (Tropicana, acqua).</summary>
    public static double DrinkAmount(ReadyItem drink, ReadyMenuSize size) => drink.Sizes.Count == 1 ? drink.Sizes[0].Amount : size.DrinkMl;

    /// <summary>Le parti di un menu con le quantità: panino (o nuggets), contorno, bevanda ed eventuale salsa.</summary>
    public static List<(ReadyItem Item, double Amount)> MenuParts(ReadyItem main, ReadyMenuSize size, ReadyItem side, ReadyItem? drink, ReadyItem? sauce)
    {
        var parts = new List<(ReadyItem, double)> { (main, main.MenuAmount ?? 1), (side, side.DefaultAmount) };
        if (drink is not null) parts.Add((drink, DrinkAmount(drink, size)));
        if (sauce is not null) parts.Add((sauce, 1));
        return parts;
    }

    /// <summary>Panino e contorno standard del formato, senza bevanda: per dare un'idea del menu nell'elenco.</summary>
    public static Nutrients MenuBase(ReadyItem main, ReadyMenuSize size) =>
        main.Of(main.MenuAmount ?? 1) + Get(size.SideKey).Of(Get(size.SideKey).DefaultAmount);

    // ---- Dati ----

    /// <summary>
    /// Prodotto a pezzi con i valori dichiarati per una porzione di <paramref name="grams"/> grammi che contiene
    /// <paramref name="pieces"/> pezzi (di solito 1).
    /// </summary>
    static ReadyItem P(string key, string name, ReadyGroup group, string piece, double grams,
        double kcal, double protein, double carbs, double sugars, double fat, double fiber,
        string? words = null, double? menu = null, string? menuName = null, double pieces = 1,
        ReadySize[]? sizes = null, int defaultSize = 0, string? note = null, string? shortName = null) => new()
    {
        Key = "mcd-" + key, Chain = McDonalds, Name = name, Group = group, Short = shortName,
        Kcal = Per100(kcal, grams), Protein = Per100(protein, grams), Carbs = Per100(carbs, grams),
        Sugars = Per100(sugars, grams), Fat = Per100(fat, grams), Fiber = Per100(fiber, grams),
        Piece = piece, PieceGrams = Math.Round(grams / pieces, 2), Words = words, MenuAmount = menu, MenuName = menuName,
        Sizes = sizes ?? Array.Empty<ReadySize>(), DefaultSize = defaultSize, Note = note,
    };

    /// <summary>Bevanda con i valori per 100 ml.</summary>
    static ReadyItem D(string key, string name, double kcal, double carbs, double sugars, double protein = 0, double fiber = 0,
        string? words = null, ReadySize[]? sizes = null, int defaultSize = 1, string? shortName = null) => new()
    {
        Key = "mcd-" + key, Chain = McDonalds, Name = name, Group = ReadyGroup.Bevande, Liquid = true, Short = shortName,
        Kcal = kcal, Protein = protein, Carbs = carbs, Sugars = sugars, Fat = 0, Fiber = fiber,
        Words = words, Sizes = sizes ?? Glass, DefaultSize = sizes is null ? defaultSize : 0,
    };

    static double Per100(double perPortion, double grams) => Math.Round(perPortion * 100 / grams, 2);

    static IReadOnlyList<ReadyItem> Build() => new List<ReadyItem>
    {
        // Panini: valori per porzione di mcdonalds.it (kcal, proteine, carboidrati, zuccheri, grassi, fibre).
        P("big-mac", "Big Mac", ReadyGroup.Panini, "panino", 235, 544, 27, 42, 8.8, 29, 4.0, "bigmac hamburger manzo", menu: 1),
        P("crispy-mcbacon", "Crispy McBacon", ReadyGroup.Panini, "panino", 168, 510, 28, 32, 6.3, 29, 2.9, "hamburger manzo bacon pancetta", menu: 1),
        P("gran-crispy-mcbacon", "Gran Crispy McBacon", ReadyGroup.Panini, "panino", 239, 750, 41, 40, 6.5, 47, 1.8, "hamburger manzo bacon pancetta", menu: 1),
        P("double-cheeseburger", "Double Cheeseburger", ReadyGroup.Panini, "panino", 179, 457, 27, 31, 7.9, 24, 2.5, "hamburger manzo formaggio doppio", menu: 1),
        P("cheeseburger", "Cheeseburger", ReadyGroup.Panini, "panino", 120, 306, 16, 30, 7.3, 13, 2.3, "hamburger manzo formaggio", menu: 1),
        P("hamburger", "Hamburger", ReadyGroup.Panini, "panino", 106, 258, 13, 29, 6.8, 9.4, 2.3, "manzo", menu: 1),
        P("mcchicken", "McChicken", ReadyGroup.Panini, "panino", 194, 446, 21, 46, 6.4, 19, 2.5, "pollo chicken", menu: 1),
        P("mccrunchy-chicken", "McCrunchy Chicken", ReadyGroup.Panini, "panino", 202, 359, 17, 44, 8.1, 12, 3.2, "pollo", menu: 1),
        P("double-chicken-bbq", "Double Chicken BBQ", ReadyGroup.Panini, "panino", 216, 574, 23, 65, 9.7, 24, 2.9, "pollo barbecue", menu: 1),
        P("chickenburger", "Chickenburger", ReadyGroup.Panini, "panino", 112, 323, 12, 37, 4.7, 14, 2.0, "pollo", menu: 1),
        P("mcwrap-pollo-parmigiano", "McWrap pollo croccante e Parmigiano Reggiano", ReadyGroup.Panini, "wrap", 217, 535, 27, 49, 8.3, 25, 2.8, "piadina pollo", menu: 1),
        P("filet-o-fish", "Filet-O-Fish", ReadyGroup.Panini, "panino", 136, 327, 15, 36, 5.4, 14, 2.3, "pesce merluzzo fish", menu: 1),

        // Chicken McNuggets: il sito dà i valori della porzione da 4 (72,6 g).
        P("chicken-mcnuggets", "Chicken McNuggets", ReadyGroup.Pollo, "pezzo", 72.6, 175, 11, 14, 0.5, 8.3, 0.6, "nuggets crocchette",
            menu: 6, menuName: "Chicken McNuggets x6", pieces: 4,
            sizes: new ReadySize[] { new("4 pezzi", 4), new("6 pezzi", 6), new("9 pezzi", 9), new("20 pezzi", 20) }, defaultSize: 1),

        P("patate-regolari", "Patate regolari", ReadyGroup.Contorni, "porzione", 79, 226, 3.0, 27, 0.3, 11, 3.4, "patatine fritte piccole"),
        P("patatine-medie", "Patatine medie", ReadyGroup.Contorni, "porzione", 115, 327, 4.3, 39, 0.4, 16, 4.8, "patate fritte"),
        P("patatine-grandi", "Patatine grandi", ReadyGroup.Contorni, "porzione", 150, 428, 5.6, 51, 0.5, 21, 6.3, "patate fritte"),
        P("ricche-cheddar", "Le Ricche Cheddar", ReadyGroup.Contorni, "porzione", 144, 386, 7.2, 42, 0.4, 20, 4.1, "patatine patate fritte formaggio"),
        P("ricche-cheesebacon", "Le Ricche Cheese&Bacon", ReadyGroup.Contorni, "porzione", 154, 428, 11, 42, 0.6, 23, 4.1, "patatine patate fritte formaggio pancetta bacon"),
        P("insalata-verde", "Insalata verde con pomodoro", ReadyGroup.Contorni, "porzione", 100, 25, 1.7, 3.0, 2.1, 0.5, 1.5, "verdura", shortName: "Insalata verde",
            note: "McDonald's non dichiara il peso: i valori sono quelli di una porzione, che qui vale 100 g."),

        // Bevande alla spina: i valori per porzione del sito sono per 0,4 L (Coca-Cola 168 kcal = 42 kcal per 100 ml).
        D("coca-cola", "Coca-Cola", 42, 10.5, 10.5, words: "coca cola coke gassata"),
        D("coca-cola-zero", "Coca-Cola Zero", 0.25, 0, 0, words: "coca cola zero coke senza zucchero"),
        D("fanta", "Fanta", 48, 11.75, 11.75, words: "aranciata gassata"),
        D("sprite-zero", "Sprite Zero", 0.75, 0, 0, words: "gassosa limone senza zucchero"),
        D("lipton-pesca-zero", "Lipton Ice Tea Pesca Zero", 0.75, 0, 0, words: "te the tea pesca senza zucchero", shortName: "Ice Tea Pesca Zero"),
        D("lipton-limone-zero", "Lipton Ice Tea Limone Zero", 0.75, 0, 0, words: "te the tea limone senza zucchero", shortName: "Ice Tea Limone Zero"),
        D("acqua", "Acqua naturale", 0, 0, 0, words: "acqua minerale san benedetto bottiglia", sizes: new ReadySize[] { new("0,5 L", 500) }, shortName: "Acqua"),
        D("tropicana", "Tropicana arancia", 41.2, 9.2, 8.8, protein: 0.8, fiber: 0.4, words: "succo arancia spremuta bottiglia",
            sizes: new ReadySize[] { new("0,25 L", 250) }, shortName: "Tropicana 0,25 L"),

        P("cono", "Cono gelato", ReadyGroup.Dolci, "cono", 91, 140, 3.6, 24, 17, 3.6, 0.3, "gelato fiordilatte"),
        P("sundae-cioccolato", "Sundae Cioccolato", ReadyGroup.Dolci, "coppetta", 151, 278, 5.5, 46, 41, 8.2, 1.3, "gelato coppa"),
        P("mcflurry-oreo", "McFlurry Oreo", ReadyGroup.Dolci, "coppetta", 163, 275, 6.5, 45, 34, 7.7, 0.7, "gelato biscotti"),
        P("milkshake-vaniglia", "Milkshake Vaniglia", ReadyGroup.Dolci, "bicchiere", 206, 239, 6.3, 43, 39, 4.4, 0, "frappe frullato"),

        P("ketchup", "Ketchup", ReadyGroup.Salse, "bustina", 29, 33, 0.5, 7.4, 6.0, 0.1, 0, "pomodoro"),
        P("maionese", "Maionese", ReadyGroup.Salse, "bustina", 24, 175, 0.2, 0.8, 0.5, 19, 0, "maionese"),
        P("salsa-barbecue", "Salsa Barbecue", ReadyGroup.Salse, "bustina", 29, 48, 0.2, 11, 9.3, 0.3, 0, "bbq", shortName: "Barbecue"),
        P("salsa-agrodolce", "Salsa Agrodolce", ReadyGroup.Salse, "bustina", 29, 51, 0.1, 12, 10.2, 0.3, 0, "agrodolce", shortName: "Agrodolce"),
    };
}
