using Android.App;
using Android.OS;
using Android.Runtime;

namespace MyJFit.App;

// Dichiarata a mano in AndroidManifest.xml (deve precedere l'activity-alias di Android 14+).
[Register("it.pesoforma.app.PermissionsRationaleActivity")]
public class PermissionsRationaleActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var pad = (int)(20 * (Resources?.DisplayMetrics?.Density ?? 2));
        var text = new Android.Widget.TextView(this)
        {
            Text =
                "MyJFit — uso dei dati\n\n" +
                "L'app legge da Health Connect allenamenti, battito, battito a riposo, passi, distanze, sonno, VO2max, peso e grasso corporeo " +
                "per mostrarti andamento del peso, zone degli allenamenti e piano della settimana.\n\n" +
                "• Legge soltanto: non scrive e non cancella nulla in Health Connect.\n" +
                "• I dati restano sul telefono, in un archivio dell'app. Non c'è nessun server.\n" +
                "• In rete l'app chiede solo: le previsioni del tempo per il luogo impostato (Open-Meteo), lo sfondo delle mappe " +
                "(OpenStreetMap, che vede la zona mostrata), i valori degli alimenti che cerchi (Open Food Facts) e se c'è una versione nuova (GitHub). " +
                "I dati di salute non escono dal telefono.\n\n" +
                "Puoi revocare i permessi in qualsiasi momento dalle impostazioni di Health Connect.",
            TextSize = 16f,
        };
        text.SetPadding(pad, pad, pad, pad);
        var scroll = new Android.Widget.ScrollView(this);
        scroll.AddView(text);
        SetContentView(scroll);
    }
}
