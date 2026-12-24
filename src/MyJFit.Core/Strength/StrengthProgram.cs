namespace MyJFit.Core.Strength;

public sealed record Exercise(string AnimationId, string Name, string Dose, string[] Cues, string? Easier = null, string? Harder = null, string? View = null, int? WorkSec = null);

public sealed record StrengthSession(string Code, string Title, string Focus, string Format, int RestBetweenSec, int RestBetweenRoundsSec, Exercise[] Exercises)
{
    public bool IsTimed => Exercises.All(e => e.WorkSec is not null);
}

/// <summary>La scheda a corpo libero (dal documento "Scheda a corpo libero" e dalle animazioni).</summary>
public static class StrengthProgram
{
    public static readonly (string Name, string Dose)[] WarmUp =
    {
        ("Marcia sul posto", "1 minuto, braccia che oscillano"),
        ("Circonduzioni delle braccia", "30 secondi avanti, 30 indietro"),
        ("Slanci delle gambe", "10 per gamba, tenendoti al muro"),
        ("Squat lenti", "10, scendendo solo a metà"),
        ("Gatto-cammello", "8 volte, a quattro zampe"),
    };

    public static readonly StrengthSession A = new("A", "Giorno A", "Spinta, gambe e addome",
        "Circuito: un esercizio dopo l'altro con 30 secondi di pausa, 1–2 minuti tra un giro e l'altro.", 30, 90, new[]
        {
            new Exercise("piegamenti", "Piegamenti", "8–12 ripetizioni",
                new[] { "Corpo dritto dalla testa ai talloni.", "Gomiti a 45° dal busto, petto fin quasi al pavimento." },
                Easier: "mani su un tavolo o sul divano, oppure ginocchia a terra."),
            new Exercise("squat", "Squat", "15 ripetizioni",
                new[] { "Scendi come per sederti su una sedia, talloni a terra.", "Ginocchia nella direzione delle punte, schiena dritta." }),
            new Exercise("pike", "Piegamenti a V", "6–10 ripetizioni",
                new[] { "Sedere in alto, corpo a V rovesciata.", "Piega i gomiti e porta la testa verso il pavimento tra le mani." },
                Easier: "scendi solo a metà."),
            new Exercise("ponte", "Ponte glutei", "15 ripetizioni",
                new[] { "Spingi sui talloni e solleva il bacino.", "Spalle, anche e ginocchia in linea: un secondo su, poi giù lento." }),
            new Exercise("tocchi", "Tocchi alle spalle in plank", "20 tocchi in tutto",
                new[] { "Braccia tese, piedi un po' larghi.", "Tocca la spalla opposta senza far ruotare il bacino." }),
            new Exercise("plank", "Plank", "30–45 secondi",
                new[] { "Gomiti sotto le spalle, avambracci a terra.", "Addome contratto: il bacino non deve cadere né salire." }, WorkSec: 40),
        });

    public static readonly StrengthSession C = new("C", "Giorno C", "Corpo intero e addome",
        "Circuito: un esercizio dopo l'altro con 30 secondi di pausa, 1–2 minuti tra un giro e l'altro.", 30, 90, new[]
        {
            new Exercise("affondi", "Affondi indietro", "10 per gamba, alternando",
                new[] { "Passo lungo indietro, ginocchio dietro verso il pavimento.", "Busto dritto; risali spingendo sul tallone davanti." }),
            new Exercise("piegamenti", "Piegamenti", "fermati quando te ne restano 1–2",
                new[] { "Stessa tecnica del giorno A.", "Scegli la variante: mani rialzate, ginocchia a terra o classici." }),
            new Exercise("dip", "Dip sulla sedia", "8–12 ripetizioni",
                new[] { "Sedia robusta contro il muro, dita in avanti.", "Piega i gomiti all'indietro fino a circa 90°, poi risali." },
                Harder: "gambe tese. Se senti fastidio alle spalle, scendi meno."),
            new Exercise("polpacci", "Sollevamenti sui polpacci", "15–20 ripetizioni",
                new[] { "Talloni fuori dal gradino, una mano al muro.", "Su in punta, un secondo, poi giù lento sotto il livello del gradino." }),
            new Exercise("superman", "Superman", "12 ripetizioni",
                new[] { "A pancia in giù, braccia tese in avanti.", "Solleva braccia, petto e gambe di pochi centimetri e tieni due secondi." }),
            new Exercise("deadbug", "Dead bug", "10 per lato",
                new[] { "Zona lombare sempre appoggiata a terra.", "Allunga braccio e gamba opposti, torna e cambia lato." },
                View: "Si muovono insieme il braccio di un lato e la gamba dell'altro."),
            new Exercise("plankLat", "Plank laterale", "20–30 secondi per lato",
                new[] { "Gomito sotto la spalla, corpo dritto.", "Tieni il bacino alto per tutto il tempo." },
                Easier: "ginocchia a terra.", View: "Figura vista di fronte.", WorkSec: 25),
        });

    public static readonly StrengthSession Rain = new("P", "Circuito pioggia", "Al posto della camminata, senza salti",
        "40 secondi di lavoro e 20 di pausa per esercizio, un minuto tra un giro e l'altro. Ritmo sostenuto: devi riuscire a dire frasi brevi.", 20, 60, new[]
        {
            new Exercise("marcia", "Marcia con ginocchia alte", "40 secondi",
                new[] { "Ginocchia all'altezza delle anche.", "Braccia che oscillano, senza saltare." }, WorkSec: 40),
            new Exercise("squat", "Squat", "40 secondi",
                new[] { "Come nel giorno A, a ritmo regolare.", "Talloni a terra, schiena dritta." }, WorkSec: 40),
            new Exercise("burpee", "Burpee senza salto", "40 secondi",
                new[] { "Mani a terra, porta indietro un piede alla volta fino al plank.", "Torna avanti un piede alla volta e rialzati, senza saltare." }, WorkSec: 40),
            new Exercise("climber", "Mountain climber lenti", "40 secondi",
                new[] { "Plank a braccia tese.", "Porta un ginocchio alla volta verso il petto, senza saltellare." }, WorkSec: 40),
            new Exercise("tocchi", "Tocchi alle spalle in plank", "40 secondi",
                new[] { "Come nel giorno A.", "Bacino fermo, respiro regolare." }, WorkSec: 40),
            new Exercise("bici", "Crunch a bicicletta", "40 secondi",
                new[] { "Mani dietro la testa, spalle sollevate da terra.", "Gomito verso il ginocchio opposto, alternando." },
                View: "Il gomito di un lato va verso il ginocchio dell'altro.", WorkSec: 40),
        });

    public static readonly StrengthSession[] All = { A, C, Rain };

    public static StrengthSession? ByCode(string code) => All.FirstOrDefault(s => s.Code == code);

    /// <summary>Giri consigliati: dalla seconda settimana (dal 23 novembre) 3 per A e C e 4 per il circuito pioggia.</summary>
    public static int RoundsFor(string code, DateOnly date)
    {
        var firstWeek = date <= new DateOnly(2026, 11, 22);
        return code == "P" ? (firstWeek ? 3 : 4) : (firstWeek ? 2 : 3);
    }

    public static readonly string[] Rules =
    {
        "Lascia sempre 1–2 ripetizioni di riserva: mai fino allo sfinimento.",
        "Quando fai il massimo delle ripetizioni in tutti i giri, passa alla variante più difficile.",
        "Dolore a un'articolazione, non la normale fatica: salta quell'esercizio.",
        "Espira durante lo sforzo, senza trattenere il fiato.",
    };
}
