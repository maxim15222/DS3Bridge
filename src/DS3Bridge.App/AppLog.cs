using System.Text;

namespace DS3Bridge.App;

internal sealed class AppLog
{
    private readonly object _lock = new();
    private readonly string _file;

    public string LogDirectory { get; }

    public AppLog()
    {
        LogDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DS3Bridge",
            "logs");
        Directory.CreateDirectory(LogDirectory);
        _file = Path.Combine(LogDirectory, "ds3bridge.log");

        try
        {
            if (File.Exists(_file) && new FileInfo(_file).Length > 2 * 1024 * 1024)
                File.Move(_file, Path.Combine(LogDirectory, "ds3bridge.old.log"), overwrite: true);
        }
        catch
        {
        }
    }

    public void Info(string message) => Write("INFO", message);
    public void Error(string message) => Write("ERROR", message);

    private void Write(string level, string message)
    {
        try
        {
            lock (_lock)
            {
                File.AppendAllText(
                    _file,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}",
                    Encoding.UTF8);
            }
        }
        catch
        {
        }
    }
}
