namespace MyJFit.Core.Plan;

/// <summary>Il titolo grande della schermata Oggi: che cosa c'è da fare (o che cosa hai già fatto), in poche parole.</summary>
public static class DayHeadline
{
    public static string For(PlanDay? day)
    {
        // Le attività vere del giorno: quelle saltate o spostate non contano.
        var items = (day?.Items ?? new()).Where(i => i.Activity != Activity.Rest && i.Status is (PlanStatus.Planned or PlanStatus.Done)).ToList();
        if (items.Count == 0) return "Oggi si recupera";
        var todo = items.Where(i => i.Status == PlanStatus.Planned).ToList();
        if (todo.Count == 0) return items.Count > 1 ? "Tutto fatto" : Done(items[0].Activity);
        if (todo.Count < items.Count) return todo.Count == 1 ? "Manca solo " + Left(todo[0].Activity) : "Ancora un po' da fare";
        if (todo.Any(i => i.Activity == Activity.LongRun)) return "Oggi si corre";
        if (todo.Count > 1) return "Passo svelto e forza";
        return todo[0].Activity == Activity.LunchWalk ? "Oggi si cammina" : "Oggi forza";
    }

    static string Done(Activity a) => a switch { Activity.LongRun => "Corsa fatta", Activity.LunchWalk => "Camminata fatta", _ => "Forza fatta" };

    static string Left(Activity a) => a switch { Activity.LongRun => "la corsa", Activity.LunchWalk => "la camminata", _ => "la forza" };
}
