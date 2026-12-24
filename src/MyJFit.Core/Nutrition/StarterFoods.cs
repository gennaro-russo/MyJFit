using MyJFit.Core.Store;

namespace MyJFit.Core.Nutrition;

/// <summary>
/// Primo avvio del diario: gli alimenti della colazione di tutti i giorni e il piatto «Colazione».
/// Valori per 100 g da etichette reali (Open Food Facts); vanno sostituiti con quelli dei prodotti che compri davvero.
/// </summary>
public static class StarterFoods
{
    public static void EnsureSeeded(DataStore store)
    {
        if (store.CountFoods() > 0) return;

        var yogurt = new Food
        {
            Name = "Yogurt greco 0%", Brand = "Fage Total", Kcal = 54, Protein = 10.3, Carbs = 3.0, Sugars = 3.0, Fat = 0, Fiber = 0,
            Source = "Open Food Facts", Barcode = "5201054015681",
        };
        var almonds = new Food
        {
            Name = "Mandorle tritate", Kcal = 617, Protein = 22.0, Carbs = 4.8, Sugars = 4.4, Fat = 54.0, Fiber = 12.0,
            Source = "Open Food Facts", Note = "Valori di un'etichetta tipica (Dr. Oetker): se compri un'altra marca, correggili.",
        };
        var oats = new Food
        {
            Name = "Fiocchi d'avena", Kcal = 376, Protein = 13.0, Carbs = 59.0, Sugars = 1.5, Fat = 7.5,
            Source = "Open Food Facts", Note = "Valori di un'etichetta tipica: se la tua confezione dice altro, correggili.",
        };
        var cocoa = new Food
        {
            Name = "Cacao amaro in polvere", Brand = "Conad", Kcal = 433, Protein = 23.0, Carbs = 16.0, Sugars = 0.4, Fat = 25.0, Fiber = 26.0,
            Source = "Open Food Facts", Barcode = "8003160540012",
        };
        var coffee = new Food
        {
            Name = "Caffè lungo", Liquid = true, Kcal = 4, Protein = 0.1, Carbs = 0.8, Sugars = 0, Fat = 0.1,
            PieceName = "tazzina", PieceGrams = 60, Source = "stima", Note = "Un caffè lungo ha 2–3 kcal.",
        };
        var sweetener = new Food
        {
            Name = "Dolcificante liquido", Liquid = true, Kcal = 0, Protein = 0, Carbs = 0, Sugars = 0, Fat = 0,
            PieceName = "goccia", PieceGrams = 0.05, Source = "etichetta", Note = "Senza calorie.",
        };
        var chips = new Food
        {
            Name = "Gocce di cioccolato fondente", Kcal = 499, Protein = 6.3, Carbs = 55.8, Sugars = 49.6, Fat = 26.0, Fiber = 8.2,
            Source = "Open Food Facts", Note = "Valori di un'etichetta tipica: se compri un'altra marca, correggili.",
        };
        var oil = new Food
        {
            Name = "Olio extravergine d'oliva", Liquid = false, Kcal = 899, Protein = 0, Carbs = 0, Sugars = 0, Fat = 99.9, Fiber = 0,
            PieceName = "cucchiaio", PieceGrams = 10, Source = "tabelle CREA",
        };
        foreach (var f in new[] { yogurt, almonds, oats, cocoa, coffee, sweetener, chips, oil }) store.SaveFood(f);

        var mix = NutritionMath.Mix("Mix avena e cacao", new[] { (oats, 90.0), (cocoa, 10.0) });
        store.SaveFood(mix);

        store.SaveDish(new Dish
        {
            Name = "Colazione",
            DefaultMeal = Meal.Colazione,
            Items = new List<Portion>
            {
                new(yogurt.Id, 180),
                new(almonds.Id, 20),
                new(mix.Id, 30),
                new(coffee.Id, 60, 1),
                new(sweetener.Id, 0.1, 2),
            },
            Note = "Quando aggiungi le gocce di cioccolato, mettile dal diario solo quel giorno.",
        });
    }
}
