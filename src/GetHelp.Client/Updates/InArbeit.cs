namespace GetHelp.Client.Updates;

/// <summary>
/// Sagt dem Update, das als SYSTEM außerhalb der Sitzung läuft, dass hier gerade jemand schreibt. Je Sitzung ein eigener Name:
/// Auf einem Terminalserver gehört das Zeichen dem Benutzer, der es angelegt hat.
/// </summary>
internal sealed class InArbeit : IDisposable {
    private readonly EventWaitHandle? _zeichen;

    public InArbeit(int sitzung) {
        try {
            _zeichen = new EventWaitHandle(false, EventResetMode.ManualReset, Name(sitzung));
        } catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException) {
            // Der Name ist anders belegt. Dann nimmt das Update keine Rücksicht, alles andere geht trotzdem.
        }
    }

    public void Setzen(bool inArbeit) {
        if (inArbeit) {
            _zeichen?.Set();
        } else {
            _zeichen?.Reset();
        }
    }

    public static bool In(int sitzung) {
        try {
            if (!EventWaitHandle.TryOpenExisting(Name(sitzung), out var zeichen)) {
                return false;
            }
            using (zeichen) {
                return zeichen.WaitOne(0);
            }
        } catch (Exception e) when (e is UnauthorizedAccessException or IOException) {
            return false;
        }
    }

    public void Dispose() => _zeichen?.Dispose();

    private static string Name(int sitzung) => $@"Global\GetHelp.InArbeit.{sitzung}";
}
