using MyJFit.Core;

namespace MyJFit.UI;

/// <summary>Una spiegazione «i»: titolo e blocchi di testo (con «• » per gli elenchi e ** per il grassetto).</summary>
public sealed record InfoTopic(string Title, IReadOnlyList<string> Blocks);

/// <summary>
/// Le spiegazioni dei parametri e dei metodi di calcolo, scritte una volta sola e tenute allineate al codice.
/// I numeri (fasce, limiti) vengono dal profilo, così cambiano se cambi i parametri.
/// </summary>
public static class InfoTexts
{
    public static InfoTopic? Get(string id, Profile p)
    {
        var b = p.BandThresholds;
        var z = p.ZoneThresholds;
        var anaerobicPct = (int)Math.Round(p.AnaerobicFrom * 100.0 / p.MaxHr);
        return id switch
        {
            "oggi-peso" => new("Peso di oggi", new[]
            {
                "**Stamattina**: la pesata che conta per oggi, cioè la prima tra le 5 e le 10 (le regole complete sono nella scheda Peso, alla voce «Pesate»).",
                "**Tendenza**: il peso «vero», senza gli alti e bassi dei singoli giorni (media mobile con emivita di 4 giorni, spiegata nella scheda Peso).",
                "**In 7 giorni**: tendenza di oggi meno tendenza di 7 giorni fa. È il numero che dice se stai andando nella direzione giusta.",
                "**Media settimana**: media delle pesate del mattino da lunedì a oggi; sotto, la differenza con la media della settimana scorsa.",
                "Il mini grafico mostra gli ultimi 14 giorni (o da quando ci sono le pesate): punti = pesate, linea = tendenza. Nel PDF c'è il grafico delle ultime 4 settimane, con i valori.",
            }),

            "peso-grafico" => new("Grafico del peso", new[]
            {
                "**Punti**: una pesata al giorno, quella che conta (la prima tra le 5 e le 10, senza ripetute e senza quelle subito dopo un allenamento).",
                "**Linea della tendenza**: media mobile esponenziale con emivita di 4 giorni. Ogni nuova pesata sposta la tendenza di una parte della distanza: circa il 16% se è passato un giorno, il 29% se ne sono passati due (1 − 0,5^(giorni/4)). Così un chilo d'acqua dopo una pizza sposta la tendenza di circa 160 grammi, non di un chilo.",
                "**Ritmo** (kg a settimana): pendenza della retta che passa meglio tra le pesate degli ultimi 21 giorni (minimi quadrati). Servono almeno 5 pesate distribuite su più di una settimana.",
                "**Banda chiara**: dove arriveresti alla data obiettivo perdendo da 0,25 a 0,5 kg a settimana, partendo dalla tendenza di oggi.",
                "**Linea puntinata**: dove arriveresti continuando al ritmo attuale (al massimo ±1 kg a settimana). È il numero «A questo ritmo».",
                "**Fasce grigie**: sabato e domenica.",
                "Tocca il grafico per leggere il valore di un giorno.",
            }),

            "peso-settimane" => new("Medie settimanali", new[]
            {
                "Media delle pesate del mattino da lunedì a domenica.",
                "**Cerchio vuoto**: settimana con meno di 4 pesate oppure ancora in corso: la media è meno affidabile.",
                "**Δ**: differenza con la media della settimana prima (servono almeno 2 pesate in tutte e due). Tra parentesi quando una delle due settimane ha meno di 4 pesate.",
                "**Asterisco**: per la settimana in corso il confronto è con gli stessi giorni della settimana prima (per esempio lunedì–mercoledì contro lunedì–mercoledì), così non pesa il weekend che deve ancora arrivare.",
                "Quando le settimane sono tante i numeri sopra i punti non ci stanno: tocca un punto per leggerlo, oppure apri la tabella.",
                "Il periodo segue la scelta in alto nella pagina (4 settimane, 3 mesi, tutto).",
            }),

            "peso-weekend" => new("Effetto weekend", new[]
            {
                "Differenza tra la pesata del lunedì e quella del venerdì prima.",
                "Il numero grande è la media delle ultime 4 settimane in cui ci sono tutte e due le pesate; a destra c'è l'ultimo weekend.",
                "Di solito è acqua trattenuta: pasti più salati, più carboidrati, a volte alcol. Se la tendenza continua a scendere il weekend non sta annullando la settimana; sopra 1 kg vale la pena guardare le serate.",
            }),

            "peso-mattino" => new("Quale pesata conta", new[]
            {
                "Ogni giorno conta una sola pesata: la prima tra le 5:00 e le 10:00 («conta»). Le altre restano nell'elenco con il motivo:",
                "• **ripetuta**: a meno di 2 minuti dalla pesata precedente;",
                "• **fuori orario**: prima delle 5 o dalle 10 in poi;",
                "• **non la prima**: al mattino, ma quel giorno ne conta già una;",
                "• **dopo l'allenamento: acqua**: entro 4 ore dalla fine di una corsa, o di una camminata di almeno 50 minuti. Il calo è sudore, non peso.",
                "**Picco**: la pesata conta, ma è almeno 0,8 kg sopra la tendenza del giorno prima. Quasi sempre acqua e sale: sparisce in 2–3 giorni.",
                "A destra: il grasso corporeo se la bilancia lo manda, altrimenti la differenza dalla tendenza.",
            }),

            "settimana" => new("Questa settimana", new[]
            {
                $"**Camminate a pranzo**: camminate da lunedì a venerdì iniziate tra le 11:00 e le 15:30 e lunghe almeno 25 minuti. Obiettivo: {p.LunchWalkTarget}.",
                "**Corsa lunga**: una corsa di sabato o domenica di almeno 45 minuti o più di 8 km.",
                "**Forza**: le sessioni salvate nel registro di Forza. Obiettivo: 2 (giorno A e giorno C).",
                "Tutto viene dagli allenamenti che la band scrive in Health Connect e dal registro dell'app.",
            }),

            "riposo" => new("Battito a riposo", new[]
            {
                "È il valore che la band scrive in Health Connect ogni giorno; se nello stesso giorno ce n'è più d'uno si tiene il più basso.",
                "**Allerta**: quando l'ultimo valore supera di almeno 5 bpm la media dei 14 giorni precedenti (servono almeno 4 giorni di dati).",
                "Un battito a riposo più alto del solito spesso vuol dire poco sonno, stanchezza accumulata, stress o un'influenza in arrivo: quel giorno meglio un allenamento facile.",
                "**Grafico**: linea = battito di ogni giorno; fascia grigia = media degli ultimi 14 giorni ± la variabilità (deviazione standard); linea tratteggiata = soglia di allerta (media + 5).",
            }),

            "consigli" => new("Da dove arrivano i consigli", new[]
            {
                "Al massimo tre al giorno, scelti in quest'ordine:",
                "• battito a riposo in allerta;",
                "• pesata di oggi molto sopra la tendenza (picco);",
                "• il lunedì, se il weekend ha portato almeno 1 kg;",
                "• com'è andata la corsa lunga, nelle 30 ore dopo;",
                "• la corsa lunga di domani;",
                "• camminate a pranzo che mancano, da mercoledì in poi;",
                "• tendenza in calo o in salita di almeno 0,2 kg a settimana.",
                "I consigli non usano il diario alimentare: si basano su peso, battito e allenamenti.",
            }),

            "allenamenti" => new("Allenamenti", new[]
            {
                "Corse e camminate che la band scrive in Health Connect, raggruppate per settimana.",
                "**Camminata a pranzo**: dal lunedì al venerdì, partenza tra le 11:00 e le 15:30, almeno 25 minuti.",
                "**Corsa lunga**: sabato o domenica, almeno 45 minuti o più di 8 km.",
                $"**Barretta colorata**: quanto tempo in ogni fascia del battito, da Leggera (chiaro) a VO2max (scuro); accanto, nelle corse, i minuti sopra {p.AnaerobicFrom}.",
                "**Etichette**: «Z2 rispettata» o «sopra la soglia» per le corse lunghe, «partenza veloce», picchi esclusi dal battito.",
                "**Doppioni nascosti**: la stessa attività scritta due volte in Health Connect si conta una volta sola; le copie sono in fondo alla settimana.",
            }),

            "doppioni" => new("Doppioni", new[]
            {
                "La stessa attività può arrivare più volte in Health Connect: Mi Fitness scrive l'allenamento avviato sulla band e un'altra app, per esempio Google Fit, può scriverne una copia riconosciuta da sola, spesso più corta o spezzata. Può anche succedere che la stessa app scriva due versioni della stessa sessione.",
                "**Regola**: due allenamenti che si sovrappongono per almeno metà del più breve sono la stessa attività. Si tiene quello più lungo, dando la precedenza a quelli con il percorso GPS e a quelli della band. Anche un tratto sotto i 10 minuti, che un'altra app attacca a un allenamento, conta come parte di quello.",
                "I doppioni **restano in archivio ma non contano**: settimane, piano, record e carico usano solo l'allenamento tenuto.",
                "Se il riconoscimento sbaglia, apri il doppione e tocca «Non è un doppione: mostralo». Al contrario, «Nascondi questo allenamento» in fondo alla sua scheda lo toglie dall'elenco. Le scelte fatte a mano valgono anche dopo le letture successive.",
                "Per non riceverne più: se la **Fonte** in fondo al doppione è un'altra app (non Mi Fitness), togli a quell'app, nei permessi di Health Connect, la scrittura degli allenamenti. Passi e altri dati continuano ad arrivare.",
            }),

            "corse-lunghe" => new("Corse lunghe a confronto", new[]
            {
                "Una corsa conta come lunga se è di sabato o domenica e dura almeno 45 minuti o supera gli 8 km. I tre grafici mettono in fila le corse lunghe, una dopo l'altra.",
                $"**FC media**: media del battito su tutta la corsa, senza i picchi. Limite {p.LongRunAvgLimit}: sotto, la corsa è rimasta a ritmo facile (Z2).",
                $"**Minuti sopra {p.AnaerobicFrom}**: tempo in fascia Anaerobica o VO2max ({anaerobicPct}% del massimo e oltre). Limite {p.LongRunMinutesAboveLimit} minuti.",
                "**Tempo sui primi 10 km**: quanto ci metti a passare il 10° km. Più basso a parità di battito = più in forma.",
                $"**Z2 rispettata**: media sotto {p.LongRunAvgLimit} e non più di {p.LongRunMinutesAboveLimit} minuti sopra {p.AnaerobicFrom}; altrimenti «sopra la soglia».",
                "In tutti e tre i grafici più in basso è meglio. L'asterisco accanto alla data vuol dire che quella corsa ha una nota.",
            }),

            "riepilogo" => new("Riepilogo dell'allenamento", new[]
            {
                "**Durata**: dall'inizio alla fine registrati dalla band. **Distanza** e **passo medio**: dalla distanza scritta in Health Connect.",
                "**FC media e massima**: senza i picchi da telefonata (vedi «Battito»).",
                $"**Sopra {p.AnaerobicFrom}**: minuti in fascia Anaerobica o VO2max.",
                $"**Carico (TRIMP)**: il tempo pesato per l'intensità, con la formula di Banister: ogni minuto vale r × 0,64 × e^(1,92 × r), dove r = (battito − {p.RestingHr}) / ({p.MaxHr} − {p.RestingHr}). Un minuto vicino al massimo «pesa» molto più di un minuto tranquillo. Serve a confrontare uscite diverse: più alto = più faticoso.",
                "**Primi 10 km**: tempo al passaggio del 10° km.",
            }),

            "battito" => new("Grafico del battito", new[]
            {
                "Campioni del battito scritti dalla band durante l'allenamento; la linea è la media ogni 10 secondi.",
                $"**Colori di sfondo**: le fasce di Mi Fitness. La linea continua a {p.AnaerobicFrom} è l'inizio della fascia Anaerobica; nelle corse, la tratteggiata a {p.LongRunAvgLimit} è il limite di media per la corsa lunga.",
                "**Picchi** (cerchietti): salite di oltre 15 bpm rispetto al minimo dei 30 secondi prima, che tornano giù entro 90 secondi. Succede quando prendi il telefono per rispondere e la band legge male. Non entrano in nessun calcolo, nemmeno nel battito dei parziali al km.",
                "**Buchi**: se tra due campioni passano più di 30 secondi e più del triplo dell'intervallo normale, il segnale è mancato; nei calcoli quel tratto conta al massimo per quella durata.",
                "**Deriva cardiaca**: media della seconda metà meno media della prima metà, senza i primi 10 minuti di riscaldamento (solo corse di almeno 30 minuti). Sotto 5 bpm il ritmo era sostenibile; sopra, il cuore ha dovuto lavorare sempre di più: ritmo alto, caldo, vestiti pesanti o poca acqua.",
                "Tocca il grafico per leggere il battito in un punto.",
            }),

            "fasce" => new("Fasce del battito", new[]
            {
                $"**Mi Fitness** (le stesse dell'app della band): percentuali del battito massimo, {p.MaxHr}.",
                $"• Leggera: sotto {b[0]} (meno del 60%)",
                $"• Intensiva: {b[0]}–{b[1] - 1} (60–70%)",
                $"• Aerobica: {b[1]}–{b[2] - 1} (70–80%)",
                $"• Anaerobica: {b[2]}–{b[3] - 1} (80–90%)",
                $"• VO2max: da {b[3]} (90% e oltre)",
                $"**Karvonen**: tengono conto anche del battito a riposo ({p.RestingHr}): soglia = riposo + percentuale × (massimo − riposo).",
                $"• Z1: {z[0]}–{z[1] - 1} (50–60%)",
                $"• Z2: {z[1]}–{z[2] - 1} (60–70%)",
                $"• Z3: {z[2]}–{z[3] - 1} (70–80%)",
                $"• Z4: {z[3]}–{z[4] - 1} (80–90%)",
                $"• Z5: da {z[4]} (90% e oltre)",
                "I minuti di ogni fascia sommano il tempo tra un campione e il successivo; i picchi esclusi non contano.",
                "Battito a riposo e massimo si cambiano in Impostazioni: le fasce si ricalcolano da sole.",
            }),

            "parziali" => new("Parziali al km", new[]
            {
                "**Distanza totale**: quella della sessione registrata dalla band (la stessa che mostra Mi Fitness, misurata con il GPS). Se in Health Connect c'è anche la serie minuto per minuto stimata dai passi, di solito qualche percento più lunga, non si somma.",
                "**Parziali**: se l'allenamento ha il percorso GPS (la mappa), vengono dal GPS e coincidono con quelli di Mi Fitness; altrimenti dalla serie minuto per minuto, riportata al totale della sessione (il totale torna, i singoli km possono scostarsi di qualche secondo). Il passaggio di ogni km è interpolato tra i due punti più vicini.",
                "**Tempo**: tempo totale al passaggio del km. **Passo**: quanto è durato quel km. **FC**: media del battito in quel km. L'ultima riga, se c'è, è il tratto finale più corto di un km (per esempio 11,38): il passo è riportato al km.",
                "**Partenza veloce**: il primo km è stato più di 15 secondi più veloce della media degli altri. Nelle corse lunghe conviene partire piano.",
            }),

            "confronto" => new("Rispetto al lungo precedente", new[]
            {
                "Confronto con la corsa lunga prima di questa: FC media, minuti sopra soglia, carico (TRIMP), distanza e tempo sui primi 10 km.",
                "In verde i miglioramenti: per battito, minuti sopra soglia e tempo, più basso è meglio.",
            }),

            "percorso" => new("Percorso", new[]
            {
                "È la traccia GPS che l'app che ha registrato l'allenamento (per esempio Mi Fitness) ha scritto in Health Connect. Se l'allenamento è stato registrato senza GPS, il percorso non c'è.",
                "**Colori**: la fascia del battito in quel punto (fasce di Mi Fitness). **Numeri**: i km. Pallino verde: partenza; pallino scuro: arrivo.",
                "**Consenso**: Health Connect non lascia chiedere i percorsi insieme agli altri permessi. La prima volta tocca «Mostra il percorso» (o «Consenti i percorsi» in Impostazioni) e nella finestra scegli di consentire tutti i percorsi: da quel momento arrivano da soli a ogni lettura. Se consenti solo quello, la finestra torna per ogni allenamento.",
                "Si leggono i percorsi di corse e camminate degli ultimi 75 giorni, di almeno 10 minuti: al massimo per un minuto a ogni lettura, il resto alla successiva.",
                "La mappa è di OpenStreetMap (© OpenStreetMap contributors). La traccia resta sul telefono; per disegnare lo sfondo l'app scarica i riquadri della zona dai server di OpenStreetMap, che quindi vedono quale zona stai guardando. I riquadri restano 30 giorni sul telefono.",
            }),

            "piano" => new("Come si costruisce il piano", new[]
            {
                "**Settimana tipo**: camminata a pranzo alle 12:30 dal lunedì al venerdì; forza giorno A il lunedì e giorno C il giovedì alle 19 (mai di venerdì, sempre con un giorno di riposo in mezzo); corsa lunga il sabato alle 8 (12 km in Z2); domenica riposo.",
                "**Pioggia** (probabilità di almeno il 60% o almeno 0,3 mm in un'ora): se piove tra le 12 e le 15 la camminata va alla prima ora asciutta. Se sono tutte bagnate: nei giorni di forza si fa la forza a pranzo, negli altri il circuito pioggia in casa.",
                "**Sabato**: se tra le 7 e le 10 piove per almeno 2 ore e domenica no, la corsa passa a domenica. Se alle 8 si percepiscono meno di 5 °C, si parte alla prima ora più calda (entro le 11).",
                "**Cosa mettere**: alla temperatura percepita si aggiungono 10 °C se corri o 5 °C se cammini, perché muovendoti ti scaldi. Poi: da 20 °C maglietta; 15–20 maglietta tecnica o felpa leggera; 10–15 maglia leggera a maniche lunghe; 5–10 maglia termica (con antivento e guanti leggeri per correre); sotto 5 a strati, con berretto e guanti. Con la pioggia giacca impermeabile leggera; con vento da 25 km/h antivento.",
                "**Fatta da sola**: la camminata (almeno 25 minuti) e la corsa quando la band le registra, la forza quando salvi la sessione nel registro. Puoi sempre toccare Fatta, Salta o Sposta.",
                $"**Meteo**: previsioni orarie di Open-Meteo per {p.PlaceName}, aggiornate ogni 3 ore.",
            }),

            "forza" => new("Allenamento di forza", new[]
            {
                "Esercizi a corpo libero in circuito: un esercizio dopo l'altro, 30 secondi di pausa, 1–2 minuti tra un giro e l'altro. Il circuito pioggia è a tempo: 40 secondi di lavoro e 20 di pausa.",
                "**Giri consigliati**: 3 per i giorni A e C, 4 per il circuito pioggia. Puoi cambiarli con + e − prima di iniziare.",
                "**Allenamento guidato**: il timer scandisce lavoro e pause, il telefono vibra ai cambi e lo schermo resta acceso.",
                "Quando salvi la sessione nel registro, il piano la segna come fatta.",
                "Regola d'oro: lascia sempre 1–2 ripetizioni di riserva, mai fino allo sfinimento.",
            }),

            "dati" => new("Da dove arrivano i dati", new[]
            {
                "Tutto passa da Health Connect: la band tramite Mi Fitness (allenamenti, battito, battito a riposo, sonno, passi), la bilancia tramite INSMART Health (peso e grasso), il telefono tramite Google Fit (passi). I percorsi GPS arrivano dall'app che ha registrato l'allenamento.",
                "**Prima lettura**: ultimi 120 giorni, oppure 30 se non concedi l'accesso ai dati passati. Poi si rilegge dall'ultima lettura meno 2 giorni: all'apertura e quando torni nell'app dopo più di 10 minuti.",
                "**Battito e distanza** si leggono per ogni allenamento degli ultimi 75 giorni di almeno 10 minuti, **il percorso** per corse e camminate; poi restano salvati. Se Health Connect non li dà si riprova, al massimo 3 volte per gli allenamenti di più di 2 giorni fa.",
                "**Allenamenti doppi**: se due app scrivono la stessa attività, si conta solo quella della band; l'altra resta nascosta.",
                "**Passi**: per ogni giorno si tiene la fonte che ne ha contati di più (ultimi 30 giorni).",
                "**Calorie** (per il bilancio energetico): calorie attive e totali per giorno, dalla fonte che ne ha scritte di più, ultimi 30 giorni; metabolismo basale se l'app della bilancia lo scrive. In Mi Fitness la condivisione delle calorie con Health Connect va attivata (Profilo › Dati di terze parti).",
                "Su Android 13 Health Connect si legge solo con l'app aperta: durante la lettura lo schermo resta acceso.",
                "«Rileggi tutto da capo» ricomincia dalla prima lettura. I dati restano sul telefono; con «Backup completo» ne salvi una copia da rimettere con «Ripristina».",
            }),

            "parametri" => new("Obiettivo e parametri", new[]
            {
                "**Peso obiettivo e data**: servono per la banda di stima e per «A questo ritmo» nella scheda Peso.",
                "**Battito a riposo**: serve per le zone di Karvonen e per il carico (TRIMP). Usa il valore tipico che vedi in Mi Fitness.",
                "**Battito massimo**: base delle fasce di Mi Fitness (60–90%) e di Karvonen. Se Mi Fitness usa un massimo diverso, metti lo stesso numero qui: così le fasce coincidono con quelle dell'app della band.",
                "Ogni modifica si salva subito e ricalcola fasce, grafici e consigli.",
            }),

            "diario" => new("Diario alimentare", new[]
            {
                "**Prima schermata**: in cima il grafico degli ultimi 7 giorni, una barra per giorno con le calorie dei pasti e, sopra, quelle degli extra; la linea tratteggiata è la media dei giorni in cui hai registrato qualcosa (quelli vuoti non contano). Sotto, tutti i giorni da oggi all'indietro con i loro totali: tocca un giorno (o una barra) per vedere e modificare i pasti.",
                "**Alimenti**: ognuno ha i valori per 100 g (o 100 ml se è un liquido): calorie, proteine, carboidrati, di cui zuccheri, grassi, fibre. Li prendi da Open Food Facts cercando nome e marca (o il codice a barre), oppure li copi dall'etichetta.",
                "**Calcolo**: per ogni ingrediente valore per 100 × grammi / 100; poi si somma per piatto, per pasto e per la giornata. Le calorie sono quelle dell'etichetta, non ricalcolate.",
                "**Percentuali**: quota delle calorie da proteine, carboidrati e grassi, contando 4 kcal per grammo di proteine e carboidrati e 9 per i grassi.",
                "**Piatti salvati**: una lista di ingredienti con le quantità di sempre (come la tua colazione). Quando lo aggiungi a un pasto ne viene messa una copia: puoi cambiare le quantità o aggiungere qualcosa solo per quel giorno, senza toccare il piatto salvato. Se la variante ti piace, «Salva come piatto» o «Aggiorna» la rendono quella di sempre.",
                "**Pezzi**: per alcuni alimenti puoi contare a pezzi (tazzina, goccia, cucchiaio): l'app li converte in grammi.",
                "**Pronti**: i prodotti di McDonald's con i valori che la catena pubblica sul suo sito per le ricette standard (un panino, una porzione di patatine, la bevanda per misura). Un menu mette insieme panino (o nuggets), contorno e bevanda nel formato Small (patatine medie e 0,4 L) o Large (patatine grandi e 0,5 L): nel diario è una voce sola, ma ogni parte resta modificabile. Le salse e le modifiche al panino vanno aggiunte a parte.",
                "**Piatti pronti del supermercato**: cercali in «Alimenti» su Open Food Facts; se l'etichetta indica la porzione o il peso della confezione li aggiungi con un tocco («1 porzione», «1 confezione»). Per un locale che pubblica i valori per porzione, crea l'alimento scegliendo «valori per 1 porzione»: l'app li riporta a 100 g.",
                "**Come ieri**: copia il pasto del giorno prima, quando è vuoto.",
                "**Extra**: quello che mangi fuori pasto o fuori programma, con la sua sezione e il suo totale (vedi la «i» della sezione Extra).",
                "**Precisione**: le etichette possono scostarsi dal vero anche del 10–20%, e pesare con la bilancia da cucina conta più di tutto il resto. Usa i numeri come ordine di grandezza.",
                "Open Food Facts è una banca dati libera (licenza ODbL) compilata da volontari: controlla sempre che i valori corrispondano alla tua confezione.",
            }),

            "diario-extra" => new("Extra", new[]
            {
                "Servono a tenere traccia di quello che mangi in più rispetto al previsto.",
                "**Sezione Extra**: tutto quello che mangi fuori pasto (uno spuntino in più, un caffè al bar con il cornetto, un assaggio). Si segna l'ora: quella del momento in cui lo aggiungi, che puoi cambiare.",
                "**Fuori programma**: dentro un pasto normale apri la voce e tocca «Fuori programma» per il bis, il dolce o qualcosa che non avevi previsto. Resta nel suo pasto ma conta anche tra gli extra.",
                "**Stima** (quando aggiungi): se non sai gli ingredienti bastano nome e calorie a occhio (i macronutrienti se li conosci).",
                "In cima alla giornata vedi quante calorie sono extra; in «Extra degli ultimi 30 giorni» quante volte e quanto, giorno per giorno.",
            }),

            "aggiornamenti" => new("Aggiornamenti", new[]
            {
                "L'app controlla se c'è una nuova versione all'apertura e al massimo ogni 3 ore; «Controlla aggiornamenti» lo fa subito.",
                "Se c'è, compare un foglio con le novità: «Aggiorna» scarica il file, ne controlla l'impronta (sha256) e apre l'installazione di Android (la prima volta Android chiede di consentire l'installazione da MyJFit). Il download si può annullare e si ferma da solo se la rete non risponde per un minuto.",
                "I tuoi dati restano: l'aggiornamento sostituisce solo l'app.",
            }),

            "bilancio" => new("Bilancio energetico", new[]
            {
                "**Bilancio** = calorie mangiate meno calorie consumate. Sotto zero è un deficit (perdi peso), sopra è un surplus.",
                "**Mangiate**: il totale del diario del giorno. Il giorno conta solo se ci sono almeno **pranzo e cena**: con un pasto dimenticato il deficit sembrerebbe più grande del vero. Se una sera salti davvero la cena, aggiungi alla cena una stima da 0 kcal (scheda «Stima»).",
                "**Consumate** = metabolismo basale + calorie attive della band (movimento e allenamenti, da Mi Fitness via Health Connect). Se la band scrive le calorie totali e non quelle attive, si usano quelle.",
                "**Metabolismo basale**, nell'ordine: il valore della BIA più recente (o, se manca, 370 + 21,6 × massa magra, formula di Katch-McArdle); quello scritto in Health Connect dall'app della bilancia; la formula di Mifflin-St Jeor con peso, altezza, età e sesso delle Impostazioni.",
                "**Media**: si calcola sui giorni completi degli ultimi 7 (oggi escluso, non è finito), con almeno 3 giorni. **Stima in kg**: media × 7 ÷ 7.700 kcal per chilo.",
                "**Bilancia**: il ritmo della tendenza del peso nelle ultime 3 settimane. È il controllo più affidabile: se i due numeri non tornano, di solito si mangia un po' più di quanto segnato o la band sovrastima il consumo.",
                "Quanto è preciso: le etichette e le porzioni sbagliano del 10–20%, le band tendono a sovrastimare le calorie attive, e non è contata la digestione (circa il 10% di quello che mangi). Per questo conta la media di più giorni, confrontata con la bilancia, più del numero di un singolo giorno.",
            }),

            "bia" => new("Bioimpedenza (BIA)", new[]
            {
                "La BIA misura come una debole corrente attraversa il corpo: l'acqua e i muscoli la conducono, il grasso no. Dalle misure (resistenza **Rz** e reattanza **Xc**) e dai tuoi dati lo strumento ricava acqua, massa magra e massa grassa.",
                "**Massa grassa** e **massa magra** (tutto quello che non è grasso: muscoli, organi, ossa, acqua). Per vedere se stai perdendo grasso e non muscolo guarda le due insieme: l'ideale è grasso che scende e massa magra stabile.",
                "**Acqua totale**, **extracellulare** (ECW) e **intracellulare** (ICW): l'acqua dentro le cellule va con la massa cellulare; un'ECW in aumento può voler dire ritenzione.",
                "**Angolo di fase** (PhA): dice quanto sono «in salute» le membrane delle cellule; sale con l'allenamento e una buona alimentazione. Si confronta con te stesso nel tempo.",
                "**Metabolismo basale**: le calorie che bruci a riposo. Il valore della BIA più recente entra nel bilancio energetico della schermata Oggi.",
                "Per confrontare due BIA falle nelle stesse condizioni: stessa ora, a digiuno, senza allenamento nelle ore prima, vescica vuota. Acqua e pasti spostano molto i valori.",
                "**Leggi dal referto**: scegli il PDF del referto (il modo più sicuro) oppure fotografa le pagine (dritte, ben illuminate, senza riflessi). Il testo si legge sul telefono, le foto non vengono salvate né inviate: i valori riconosciuti compaiono nel modulo, evidenziati, da controllare prima di salvare.",
                "Il lettore conosce i referti BioSmart (Gsalus Platform), Akern/Bodygram, Tanita e InBody: prende il valore di ogni voce anche se è sulla riga sotto, salta gli intervalli di riferimento (V.N.) e i numeri dei grafici, usa i valori a 50 kHz e, se il metabolismo basale è un intervallo, il valore di mezzo.",
            }),

            "record" => new("Record", new[]
            {
                "I tuoi migliori risultati di sempre, calcolati da tutti i dati dell'app. Un record c'è quando ci sono almeno **due valori da confrontare**; a parità vale il primo che l'ha raggiunto. **Nuovo** = battuto negli ultimi 7 giorni.",
                "**Peso**: contano solo le pesate che contano anche nel grafico, cioè la prima del mattino tra le 5 e le 10 e non dopo un allenamento (il calo di dopo la corsa è acqua). La **media settimanale** vale per le settimane con almeno 3 pesate; il **calo in una settimana** confronta la media con quella della settimana prima.",
                "**Corsa e camminata**: più lunga in km e in tempo; **passo medio** sulle corse di almeno 2 km e sulle camminate di almeno 3 km (pause comprese, come nel riepilogo dell'allenamento).",
                "**Miglior tempo sul km, sui 3, 5, 10 km e sulla mezza**: il tratto più veloce di quella lunghezza **dentro** una corsa, ricavato dalla distanza che la band registra durante l'allenamento (come i «migliori sforzi» delle app di corsa). Se la band non ha scritto la distanza minuto per minuto, quella corsa conta solo per distanza, durata e passo medio. Tempi più veloci di 2:45 al km sono considerati errori del GPS.",
                "**Passi e chilometri**: il giorno, la settimana (con almeno 5 giorni di dati, o quella in corso) e il mese migliori; i km sono di corsa e camminata insieme. **Giorni di fila**: giorni consecutivi con almeno un allenamento (corsa, camminata o forza di almeno 10 minuti).",
                "**Forma**: battito a riposo più basso e VO2max più alto, come li scrive la band. **Forza**: più giri completati in ogni sessione. **Composizione corporea**: dalle BIA salvate.",
                "Tocca un record per aprire l'allenamento, il peso o le BIA da cui viene. «Prima» è il record precedente: di quanto l'hai migliorato e quante volte l'hai battuto.",
            }),

            _ => null,
        };
    }
}
