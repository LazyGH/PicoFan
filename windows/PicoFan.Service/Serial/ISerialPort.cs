namespace PicoFan.Service.Serial;

public interface ISerialPort : IDisposable
{
    bool IsOpen { get; }
    string PortName { get; }
    void Open();
    void Close();
    Task WriteLineAsync(string line, CancellationToken cancellationToken);
    Task<string?> ReadLineAsync(CancellationToken cancellationToken);
}

public interface ISerialPortFactory
{
    ISerialPort Create(string portName, int baudRate);
}
