namespace NordCore.Core;

public enum GameState
{
    Idle,
    Starting,
    Running,
}

/// <summary>Leitet den Spielstatus aus regelmäßigen Prozessprüfungen ab.</summary>
public sealed class GameSession
{
    public static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan ShortRun = TimeSpan.FromSeconds(15);

    private DateTime _since;

    public GameState State { get; private set; }

    public void BeginStart(DateTime now) => Enter(GameState.Starting, now);

    /// <summary>Aktualisiert den Status und liefert eine Meldung, wenn etwas Auffälliges passiert ist.</summary>
    public string? Update(bool gameRunning, bool launcherOpen, DateTime now)
    {
        if (gameRunning)
        {
            if (State != GameState.Running)
            {
                Enter(GameState.Running, now);
            }

            return null;
        }

        var elapsed = now - _since;
        switch (State)
        {
            case GameState.Running:
                Enter(GameState.Idle, now);
                return elapsed < ShortRun
                    ? "Skyrim wurde schon nach wenigen Sekunden beendet. Falls du es nicht selbst geschlossen hast, ist es vermutlich abgestürzt."
                    : null;

            case GameState.Idle when launcherOpen:
                Enter(GameState.Starting, now);
                return null;

            case GameState.Starting when launcherOpen:
                // Im Bethesda-Launcher wartet das Spiel auf den Nutzer.
                _since = now;
                return null;

            case GameState.Starting when elapsed >= StartTimeout:
                Enter(GameState.Idle, now);
                return "Skyrim ist nach einer Minute noch nicht gestartet. Prüfe, ob Steam oder ein anderes Fenster auf eine Eingabe wartet.";

            default:
                return null;
        }
    }

    private void Enter(GameState state, DateTime now)
    {
        State = state;
        _since = now;
    }
}
