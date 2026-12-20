namespace Flow.Launcher.Core.Storage;

public interface IStorage<T> : ISavable where T : class
{
    T TryLoad();
    ValueTask<T> TryLoadAsync();
}
