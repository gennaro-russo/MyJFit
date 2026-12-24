# MyJFit

App Android personale (.NET MAUI Blazor Hybrid) per seguire peso, corse, camminate ed esercizi a corpo libero,
con il piano della settimana che si adatta al meteo. I dati arrivano da **Health Connect**
(Mi Fitness per band e allenamenti, INSMART Health per la bilancia) e restano sul telefono.

## Schermate
- **Oggi**: peso di stamattina e tendenza, alimentazione, bilancio energetico degli ultimi 7 giorni (diario meno metabolismo basale
  e calorie attive della band, confrontato con la tendenza della bilancia), cosa c'è in programma, ultimo allenamento, settimana,
  battito a riposo, consigli.
- **Peso**: tendenza (media mobile), proiezione verso l'obiettivo, medie settimanali, effetto weekend, elenco pesate.
- **Composizione corporea (BIA)**, da Peso: bioimpedenze della nutrizionista lette dal referto (foto, immagini della galleria
  o PDF) con il riconoscimento del testo di ML Kit, sul telefono e senza internet; i valori trovati riempiono il modulo e si
  controllano prima di salvare. Ultima BIA con le differenze, andamento di ogni valore, tabella, PDF. Il metabolismo basale
  dell'ultima BIA entra nel bilancio energetico.
- **Diario**: prima schermata con il grafico delle calorie degli ultimi 7 giorni (pasti ed extra, media) e tutti i giorni da oggi all'indietro con i totali; nel giorno, alimentazione con piatti salvati, quantità per ingrediente, extra fuori pasto o fuori programma, calorie e macronutrienti per piatto, pasto e giornata; alimenti da Open Food Facts o dall'etichetta (anche con i valori per porzione; per i piatti pronti «1 porzione» e «1 confezione» con un tocco). Scheda **Pronti**: prodotti McDonald's Italia con i valori dichiarati sul sito (panini, nuggets, patatine, bevande per misura, gelati, salse) e menu Small o Large composti da panino, contorno, bevanda ed eventuale salsa, aggiunti come una voce sola con le parti modificabili.
- **Attività**: corse lunghe a confronto, elenco per settimana, dettaglio con mappa del percorso (OpenStreetMap), battito, fasce, deriva e parziali al km.
  Distanza: il totale è quello della sessione registrata dalla band (come in Mi Fitness); la serie minuto per minuto (stimata dai passi, qualche percento più lunga) non si somma più: fino alla 1.8.1 la stessa corsa poteva essere contata due volte (+11 km negli ultimi secondi). I parziali vengono dal percorso GPS se c'è, altrimenti dalla serie al minuto riportata al totale; l'ultima riga è il tratto finale più corto di un km. Gli allenamenti già salvati si riparano al primo avvio della 1.8.3 e la loro distanza si rilegge da Health Connect alla sincronizzazione successiva.
  Doppioni (`Analysis/Duplicates.cs`): se la stessa attività arriva due volte (Mi Fitness e, per esempio, Google Fit che riconosce da solo corse e camminate), se ne tiene una sola: due allenamenti che si sovrappongono per almeno metà del più breve sono la stessa attività, e resta la combinazione che vale di più (minuti, percorso GPS, band). Le copie restano in archivio (`workouts.dup_of`) ma non contano in settimane, piano, record e statistiche; si vedono in fondo alla settimana e nella scheda dell'allenamento, da cui si può correggere a mano (`workouts.visibility`).
- **Forza**: giorni A e C, circuito pioggia, riscaldamento, allenamento guidato con timer e registro.
- **Piano**: settimana con meteo Open-Meteo, spostamenti per pioggia e freddo, abbigliamento consigliato.
- **Impostazioni**: Health Connect, percorsi GPS (diagnosi e consenso), obiettivo e parametri del battito, metabolismo basale
  (altezza, anno di nascita e sesso per la stima quando non c'è una BIA), aggiornamenti, backup completo e ripristino, esportazione dei dati.
- **Record** (dalla schermata Oggi, dal peso e dagli allenamenti): peso più basso (pesate del mattino), media settimanale più bassa e calo più grande in una settimana; corsa e camminata più lunghe in km e in tempo, passo medio più veloce, migliori tempi sul km, sui 3, 5, 10 km e sulla mezza (il tratto più veloce dentro una corsa); più passi in un giorno e in una settimana, più km in una settimana e in un mese; giorni di fila con un allenamento; battito a riposo più basso e VO2max più alto; più giri nella forza; BIA. Per ognuno il record precedente, di quanto è migliorato e quante volte è stato battuto; «Nuovo» per quelli degli ultimi 7 giorni.
- **Condividi in PDF** (icona in alto in ogni schermata): stato di forma (con il bilancio energetico e i nuovi record), peso, BIA, record, diario degli ultimi 7 giorni,
  allenamenti, singolo allenamento con mappa, forza e piano. A5 verticale, grafici vettoriali presi dalla schermata con i colori chiari;
  jsPDF e svg2pdf.js (MIT) e il font Roboto (SIL OFL 1.1) sono dentro l'app in `wwwroot/pdf`, niente internet.

I percorsi GPS scritti da altre app (per esempio Mi Fitness) richiedono un consenso a parte: Health Connect non lo concede
con la richiesta normale dei permessi, ma solo dalla finestra di un percorso (dove si può scegliere di consentirli tutti)
o dalle sue impostazioni.

Il pacchetto Android resta `it.pesoforma.app` (nome della prima versione): cambiarlo farebbe perdere i dati e gli aggiornamenti.

## Struttura
| Cartella | Contenuto |
|---|---|
| `src/MyJFit.Core` | modelli, archivio SQLite, analisi di peso e allenamenti, piano e meteo |
| `src/MyJFit.UI` | schermate Razor, grafici SVG, stili (`wwwroot/pf.css`) e animazioni degli esercizi (`pf.js`) |
| `src/MyJFit.App` | app Android: lettura da Health Connect, aggiornamento automatico, servizi del telefono |
| `tools/MyJFit.Preview` | anteprima nel browser con dati finti (`dotnet run`, poi http://localhost:5000) |
| `tests/MyJFit.Tests` | controlli veloci sulla logica (`dotnet run --project tests/MyJFit.Tests`) |

## Compilare
```
dotnet publish src/MyJFit.App -f net10.0-android -c Release
```
L'APK firmato è in `src/MyJFit.App/bin/Release/net10.0-android/publish/it.pesoforma.app-Signed.apk`.

La firma usa la chiave fissa della cartella `firma/`: `PesoForma.keystore` (il nome viene dalla prima versione dell'app)
e `firma.props` con alias e password. La cartella è fuori dal repository: tienine una copia di scorta.
Senza la stessa chiave Android non installa gli aggiornamenti sopra la versione esistente.

## Pubblicare un aggiornamento
1. Alza `ApplicationVersion` (numero di build) in `src/MyJFit.App/MyJFit.App.csproj`.
2. Compila in Release.
3. `scripts/pubblica-aggiornamento.sh <apk firmato> "Novità"`: rifiuta l'APK se package, versione o build non
   corrispondono al csproj o se la firma non è quella di MyJFit.
4. Controllo come lo vedrebbe l'app installata: `dotnet run --project tests/MyJFit.Tests -- --pubblicazione docs/update`.
5. `git add -f docs/update && git commit && git push`.

Dalla 1.8.1 l'app legge `docs/update/latest.json` direttamente dal repository
(`https://raw.githubusercontent.com/gennaro-russo/MyJFit/main/docs/update/latest.json`, poi GitHub Pages come
seconda strada) all'apertura e ogni 3 ore: basta che il repository pubblico MyJFit esista, le Pages non servono.
Le versioni fino alla 1.8.0 guardano solo le Pages (`https://gennaro-russo.github.io/MyJFit/update/latest.json`).
In Impostazioni → Aggiornamenti c'è il pulsante per controllare subito; finché il repository non c'è
la risposta è 404 e il controllo manuale lo dice. Controllo, download (file `.part`, impronta sha256,
file già scaricato riusato) e messaggi sono in `UpdateClient` (MyJFit.Core) e hanno i loro test, anche contro
GitHub Pages vero con `-- --rete`.

## Marchio e grafica

- Il segno è una J fatta di due corsie di pista d'atletica, con il punto corallo come testa del corridore. Icona, apertura, logo nell'app e
  nei PDF si generano tutti da `scripts/marchio.py` (serve Barlow Condensed ExtraBold Italic): si modifica lo script, non i file.
- Colori: petrolio `#06423D`, menta `#38E0C4`, corallo `#FF6A3D` (solo logo e record). I colori dei grafici hanno token propri in `pf.css`.
- Titoli e numeri in Barlow Condensed corsivo (`wwwroot/fonts`, licenza SIL OFL 1.1), testi nel carattere di sistema.
