namespace Flow.Launcher.Core.Storage;

public interface ISavable
{
    bool TrySave();
    bool TrySaveIfLoaded() => TrySave();
}
