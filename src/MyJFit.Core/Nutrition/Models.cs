using System.Text.Json.Serialization;

namespace MyJFit.Core.Nutrition;

/// <summary>I quattro pasti del giorno più «Extra»: quello che mangi fuori pasto o fuori programma.</summary>
public enum Meal { Colazione = 0, Pranzo = 1, Spuntino = 2, Cena = 3, Extra = 4 }

/// <summary>Stima veloce di qualcosa di cui non conosci gli ingredienti (una fetta di torta, un cornetto al bar).</summary>
public sealed class QuickNutrients
{
    public double Kcal { get; set; }
    public double? Protein { get; set; }
    public double? Carbs { get; set; }
    public double? Fat { get; set; }
}

/// <summary>Un alimento con i valori per 100 g (o 100 ml se liquido), presi dall'etichetta, da Open Food Facts o a mano.</summary>
public sealed class Food
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Brand { get; set; }
    /// <summary>Se true i valori sono per 100 ml e le quantità in ml.</summary>
    public bool Liquid { get; set; }
    public double Kcal { get; set; }
    public double Protein { get; set; }
    public double Carbs { get; set; }
    public double? Sugars { get; set; }
    public double Fat { get; set; }
    public double? Fiber { get; set; }
    /// <summary>Unità a pezzi, per esempio «tazzina», «goccia», «fetta»: quanti grammi (o ml) vale un pezzo.</summary>
    public string? PieceName { get; set; }
    public double? PieceGrams { get; set; }
    /// <summary>Peso (o volume) della confezione intera, per aggiungerla con un tocco.</summary>
    public double? PackGrams { get; set; }
    public string Source { get; set; } = "a mano";
    public string? Barcode { get; set; }
    /// <summary>Chiave del prodotto nel catalogo dei prodotti pronti (per esempio «mcd-big-mac»), se viene da lì.</summary>
    public string? Catalog { get; set; }
    public string? Note { get; set; }
    public bool Archived { get; set; }

    [JsonIgnore] public string Unit => Liquid ? "ml" : "g";
    [JsonIgnore] public string Display => string.IsNullOrWhiteSpace(Brand) ? Name : $"{Name} · {Brand}";
}

/// <summary>Una quantità di un alimento dentro un piatto o una voce del diario. Pieces è valorizzato se la quantità è stata data a pezzi.</summary>
public sealed record Portion(long FoodId, double Grams, double? Pieces = null);

/// <summary>Un piatto salvato (come la colazione di tutti i giorni) da caricare nel diario con un tocco.</summary>
public sealed class Dish
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public Meal? DefaultMeal { get; set; }
    public List<Portion> Items { get; set; } = new();
    public string? Note { get; set; }
    public int Uses { get; set; }
    public DateTimeOffset? LastUsed { get; set; }
}

/// <summary>
/// Un piatto o un alimento mangiato in un pasto di un giorno. Gli ingredienti sono una copia:
/// cambiare le quantità di oggi non cambia il piatto salvato.
/// </summary>
public sealed class DiaryEntry
{
    public long Id { get; set; }
    public DateOnly Date { get; set; }
    public Meal Meal { get; set; }
    public string Name { get; set; } = "";
    public long? DishId { get; set; }
    public List<Portion> Items { get; set; } = new();
    public DateTimeOffset Created { get; set; }
    /// <summary>Mangiato in più rispetto al previsto, anche dentro un pasto normale (il bis, il dolce).</summary>
    public bool OffPlan { get; set; }
    /// <summary>Ora in cui l'hai mangiato (per gli extra).</summary>
    public TimeOnly? Time { get; set; }
    /// <summary>Valori stimati a mano, che si sommano a quelli degli ingredienti.</summary>
    public QuickNutrients? Quick { get; set; }

    /// <summary>Conta come extra: aggiunto nella sezione Extra o segnato fuori programma.</summary>
    [JsonIgnore] public bool IsExtra => Meal == Meal.Extra || OffPlan;
}

/// <summary>Calorie e macronutrienti (grammi).</summary>
public readonly record struct Nutrients(double Kcal, double Protein, double Carbs, double Fat, double Sugars, double Fiber)
{
    public static readonly Nutrients Zero = new(0, 0, 0, 0, 0, 0);

    public static Nutrients operator +(Nutrients a, Nutrients b) =>
        new(a.Kcal + b.Kcal, a.Protein + b.Protein, a.Carbs + b.Carbs, a.Fat + b.Fat, a.Sugars + b.Sugars, a.Fiber + b.Fiber);

    /// <summary>Quota delle calorie da proteine, carboidrati e grassi (4, 4 e 9 kcal per grammo).</summary>
    public (double protein, double carbs, double fat) EnergyShares()
    {
        var p = Protein * 4;
        var c = Carbs * 4;
        var f = Fat * 9;
        var t = p + c + f;
        return t <= 0 ? (0, 0, 0) : (p / t, c / t, f / t);
    }
}

public static class NutritionMath
{
    public static Nutrients Of(Food f, double grams)
    {
        var k = grams / 100.0;
        return new Nutrients(f.Kcal * k, f.Protein * k, f.Carbs * k, f.Fat * k, (f.Sugars ?? 0) * k, (f.Fiber ?? 0) * k);
    }

    /// <summary>Totale di una voce del diario: ingredienti più l'eventuale stima veloce.</summary>
    public static Nutrients Of(DiaryEntry e, IReadOnlyDictionary<long, Food> foods)
    {
        var n = Of(e.Items, foods);
        if (e.Quick is { } q) n += new Nutrients(q.Kcal, q.Protein ?? 0, q.Carbs ?? 0, q.Fat ?? 0, 0, 0);
        return n;
    }

    public static Nutrients Of(IEnumerable<Portion> items, IReadOnlyDictionary<long, Food> foods)
    {
        var total = Nutrients.Zero;
        foreach (var p in items)
            if (foods.TryGetValue(p.FoodId, out var f)) total += Of(f, p.Grams);
        return total;
    }

    /// <summary>Grammi da pezzi (per esempio 2 gocce da 0,05 g).</summary>
    public static double GramsFor(Food f, double pieces) => pieces * (f.PieceGrams ?? 1);

    /// <summary>Valori per 100 g di una miscela: parti in grammi o percentuali, alimento per alimento.</summary>
    public static Food Mix(string name, IReadOnlyList<(Food food, double parts)> parts)
    {
        var total = parts.Sum(p => p.parts);
        if (total <= 0) throw new ArgumentException("Miscela vuota");
        double W(Func<Food, double> v) => parts.Sum(p => v(p.food) * p.parts / total);
        double? Wn(Func<Food, double?> v) => parts.Any(p => v(p.food) is null) ? null : parts.Sum(p => v(p.food)!.Value * p.parts / total);
        return new Food
        {
            Name = name,
            Kcal = Math.Round(W(f => f.Kcal), 1),
            Protein = Math.Round(W(f => f.Protein), 2),
            Carbs = Math.Round(W(f => f.Carbs), 2),
            Sugars = Wn(f => f.Sugars) is { } s ? Math.Round(s, 2) : null,
            Fat = Math.Round(W(f => f.Fat), 2),
            Fiber = Wn(f => f.Fiber) is { } fb ? Math.Round(fb, 2) : null,
            Source = "miscela",
            Note = "Miscela: " + string.Join(" + ", parts.Select(p => $"{Math.Round(p.parts / total * 100):0}% {p.food.Name}")),
        };
    }
}
