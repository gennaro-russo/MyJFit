using MyJFit.Core.Store;

namespace MyJFit.Core.Nutrition;

/// <summary>Operazioni del diario: aggiungere piatti e alimenti ai pasti, cambiare quantità, totali.</summary>
public static class Diary
{
    public static readonly Meal[] Meals = { Meal.Colazione, Meal.Pranzo, Meal.Spuntino, Meal.Cena };
    public static readonly Meal[] AllMeals = { Meal.Colazione, Meal.Pranzo, Meal.Spuntino, Meal.Cena, Meal.Extra };

    public static string MealName(Meal m) => m switch
    {
        Meal.Colazione => "Colazione",
        Meal.Pranzo => "Pranzo",
        Meal.Spuntino => "Spuntino",
        Meal.Cena => "Cena",
        _ => "Extra",
    };

    /// <summary>Per gli extra si segna l'ora: quella attuale se è oggi.</summary>
    static TimeOnly? TimeFor(Meal meal, DateOnly date, DateTimeOffset now) =>
        meal == Meal.Extra && DateOnly.FromDateTime(now.DateTime) == date ? new TimeOnly(now.Hour, now.Minute) : null;

    /// <summary>Pasto più probabile per quest'ora, per proporlo quando aggiungi qualcosa.</summary>
    public static Meal MealFor(TimeOnly t) => t.Hour switch
    {
        < 11 => Meal.Colazione,
        < 15 => Meal.Pranzo,
        < 18 => Meal.Spuntino,
        _ => Meal.Cena,
    };

    public static DiaryEntry AddDish(DataStore store, DateOnly date, Meal meal, Dish dish, DateTimeOffset now)
    {
        var e = new DiaryEntry { Date = date, Meal = meal, Name = dish.Name, DishId = dish.Id, Items = dish.Items.ToList(), Created = now, Time = TimeFor(meal, date, now) };
        store.SaveDiaryEntry(e);
        dish.Uses++;
        dish.LastUsed = now;
        store.SaveDish(dish);
        return e;
    }

    public static DiaryEntry AddFood(DataStore store, DateOnly date, Meal meal, Food food, Portion portion, DateTimeOffset now)
    {
        var e = new DiaryEntry { Date = date, Meal = meal, Name = food.Name, Items = new List<Portion> { portion }, Created = now, Time = TimeFor(meal, date, now) };
        store.SaveDiaryEntry(e);
        return e;
    }

    /// <summary>Più alimenti in una voce sola, per esempio un menu del fast food (panino, patatine e bevanda).</summary>
    public static DiaryEntry AddItems(DataStore store, DateOnly date, Meal meal, string name, IEnumerable<Portion> items, DateTimeOffset now)
    {
        var e = new DiaryEntry { Date = date, Meal = meal, Name = name, Items = items.ToList(), Created = now, Time = TimeFor(meal, date, now) };
        store.SaveDiaryEntry(e);
        return e;
    }

    /// <summary>Stima veloce: solo nome e calorie (e se vuoi i macronutrienti).</summary>
    public static DiaryEntry AddQuick(DataStore store, DateOnly date, Meal meal, string name, QuickNutrients quick, DateTimeOffset now)
    {
        var e = new DiaryEntry
        {
            Date = date, Meal = meal, Name = name, Quick = quick, Created = now, Time = TimeFor(meal, date, now),
        };
        store.SaveDiaryEntry(e);
        return e;
    }

    /// <summary>
    /// Totali di ogni giorno da <paramref name="to"/> all'indietro fino a <paramref name="from"/> (anche i giorni vuoti),
    /// dal più recente: pasti, extra e numero di voci.
    /// </summary>
    public static List<DiaryDayTotal> DayTotals(DataStore store, DateOnly from, DateOnly to)
    {
        var foods = store.FoodMap();
        var byDay = store.GetDiary(from, to).GroupBy(e => e.Date).ToDictionary(g => g.Key, g => g.ToList());
        var list = new List<DiaryDayTotal>();
        for (var d = to; d >= from; d = d.AddDays(-1))
        {
            var meals = Nutrients.Zero;
            var extra = Nutrients.Zero;
            int count = 0, extraCount = 0;
            if (byDay.TryGetValue(d, out var entries))
                foreach (var e in entries)
                {
                    var n = NutritionMath.Of(e, foods);
                    count++;
                    if (e.IsExtra) { extra += n; extraCount++; }
                    else meals += n;
                }
            list.Add(new DiaryDayTotal(d, meals, extra, count, extraCount));
        }
        return list;
    }

    /// <summary>
    /// Calorie mangiate in ogni giorno del periodo che ha qualcosa nel diario, con i pasti presenti:
    /// serve al bilancio energetico per capire se il giorno è stato segnato tutto.
    /// </summary>
    public static List<DayIntake> Intakes(DataStore store, DateOnly from, DateOnly to)
    {
        var foods = store.FoodMap();
        return store.GetDiary(from, to)
            .GroupBy(e => e.Date)
            .OrderBy(g => g.Key)
            .Select(g => new DayIntake(g.Key, g.Sum(e => NutritionMath.Of(e, foods).Kcal), g.Count(),
                g.Any(e => e.Meal == Meal.Pranzo), g.Any(e => e.Meal == Meal.Cena)))
            .ToList();
    }

    /// <summary>Primo giorno con qualcosa nel diario (null se è vuoto).</summary>
    public static DateOnly? FirstDay(DataStore store) => store.FirstDiaryDate();

    /// <summary>Gli extra di un periodo, dal più recente: per vedere quanto e quante volte hai mangiato in più.</summary>
    public static List<DiaryEntry> Extras(DataStore store, DateOnly from, DateOnly to) =>
        store.GetDiary(from, to).Where(e => e.IsExtra)
            .OrderByDescending(e => e.Date).ThenByDescending(e => e.Time ?? TimeOnly.MinValue).ThenByDescending(e => e.Created).ToList();

    /// <summary>Copia di un pasto di un altro giorno (per esempio «come ieri»).</summary>
    public static int CopyMeal(DataStore store, DateOnly from, DateOnly to, Meal meal, DateTimeOffset now)
    {
        var src = store.GetDiary(from, from).Where(e => e.Meal == meal).ToList();
        foreach (var e in src)
            store.SaveDiaryEntry(new DiaryEntry { Date = to, Meal = meal, Name = e.Name, DishId = e.DishId, Items = e.Items.ToList(), Created = now, Quick = e.Quick, OffPlan = e.OffPlan });
        return src.Count;
    }
}

/// <summary>Calorie mangiate in un giorno; il giorno è «completo» se ci sono almeno pranzo e cena.</summary>
public sealed record DayIntake(DateOnly Date, double Kcal, int Entries, bool HasLunch, bool HasDinner)
{
    public bool Complete => HasLunch && HasDinner;
}

/// <summary>Totali di un giorno del diario: pasti ed extra separati (Total li somma).</summary>
public sealed record DiaryDayTotal(DateOnly Date, Nutrients Meals, Nutrients Extra, int Count, int ExtraCount)
{
    public Nutrients Total => Meals + Extra;
    public bool IsEmpty => Count == 0;
}
