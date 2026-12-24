using Android.Runtime;
using Kotlin.Coroutines;
using Kotlin.Coroutines.Intrinsics;

namespace MyJFit.App.Health;

/// <summary>
/// Ponte tra le funzioni "suspend" di Kotlin (usate da Health Connect) e i Task di C#.
/// Una funzione suspend, vista da Java, riceve un Continuation come ultimo parametro e:
///  - restituisce subito il risultato, oppure
///  - restituisce COROUTINE_SUSPENDED e più tardi chiama continuation.resumeWith(risultato).
/// In caso di errore il risultato è un oggetto kotlin.Result$Failure che contiene l'eccezione.
/// </summary>
public static class KotlinAsync
{
    /// <summary>Oltre questo tempo considero Health Connect bloccato e lo segnalo, invece di restare in attesa per sempre.</summary>
    public static TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(90);

    public static async Task<Java.Lang.Object?> Call(Func<IContinuation, Java.Lang.Object?> suspendCall)
    {
        var continuation = new TaskContinuation();
        var immediate = suspendCall(continuation);
        if (immediate is not null && IsSuspended(immediate))
        {
            try
            {
                return await continuation.Task.WaitAsync(Timeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new TimeoutException($"Health Connect non ha risposto entro {Timeout.TotalSeconds:0} secondi.");
            }
        }
        if (immediate is not null && TaskContinuation.TryGetFailure(immediate, out var error))
            throw error;
        return immediate;
    }

    public static async Task<T?> Call<T>(Func<IContinuation, Java.Lang.Object?> suspendCall) where T : Java.Lang.Object
    {
        var result = await Call(suspendCall).ConfigureAwait(false);
        return result?.JavaCast<T>();
    }

    static bool IsSuspended(Java.Lang.Object value)
    {
        var marker = IntrinsicsKt.COROUTINE_SUSPENDED;
        return JNIEnv.IsSameObject(value.Handle, marker.Handle);
    }

    sealed class TaskContinuation : Java.Lang.Object, IContinuation
    {
        readonly TaskCompletionSource<Java.Lang.Object?> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<Java.Lang.Object?> Task => _tcs.Task;

        public ICoroutineContext Context => EmptyCoroutineContext.Instance;

        public void ResumeWith(Java.Lang.Object? result)
        {
            if (result is not null && TryGetFailure(result, out var error))
                _tcs.TrySetException(error);
            else
                _tcs.TrySetResult(result);
        }

        internal static bool TryGetFailure(Java.Lang.Object value, out Exception error)
        {
            error = null!;
            using var cls = value.Class;
            if (cls.Name != "kotlin.Result$Failure") return false;
            try
            {
                using var field = cls.GetDeclaredField("exception");
                field.Accessible = true;
                var thrown = field.Get(value);
                error = thrown is null
                    ? new InvalidOperationException("Errore di Health Connect senza dettagli.")
                    : thrown.JavaCast<Java.Lang.Throwable>();
            }
            catch (Exception ex)
            {
                error = new InvalidOperationException("Errore di Health Connect (dettagli non leggibili): " + ex.Message);
            }
            return true;
        }
    }
}

public static class JavaInterop
{
    public static HashSet<string> ToStringSet(Java.Lang.Object? value)
    {
        var set = new HashSet<string>();
        if (value is null) return set;
        using var collection = value.JavaCast<Java.Util.ICollection>();
        var items = collection.ToArray();
        if (items is null) return set;
        foreach (var item in items)
        {
            var s = item?.ToString();
            if (!string.IsNullOrEmpty(s)) set.Add(s);
            item?.Dispose();
        }
        return set;
    }

    public static long EpochMs(Java.Time.Instant instant)
    {
        using (instant) return instant.ToEpochMilli();
    }

    public static Java.Time.Instant ToInstant(DateTimeOffset value) =>
        Java.Time.Instant.OfEpochMilli(value.ToUnixTimeMilliseconds())!;

    public static DateTimeOffset FromEpochMs(long ms) =>
        DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
}
