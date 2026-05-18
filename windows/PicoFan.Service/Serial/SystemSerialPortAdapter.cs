using System.IO.Ports;

namespace PicoFan.Service.Serial;

public sealed class SystemSerialPortFactory : ISerialPortFactory
{
    public ISerialPort Create(string portName, int baudRate) => new SystemSerialPortAdapter(portName, baudRate);
}

public sealed class SystemSerialPortAdapter : ISerialPort
{
    private readonly SerialPort _port;

    public SystemSerialPortAdapter(string portName, int baudRate)
    {
        _port = new SerialPort(portName, baudRate)
        {
            NewLine = "\n",
            ReadTimeout = 500,
            WriteTimeout = 500,
            DtrEnable = true,
            RtsEnable = true
        };
    }

    public bool IsOpen => _port.IsOpen;
    public string PortName => _port.PortName;

    public void Open() => _port.Open();
    public void Close() => _port.Close();

    public Task WriteLineAsync(string line, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _port.Write(line + "\n");
        return Task.CompletedTask;
    }

    public Task<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                return _port.ReadLine()?.Trim();
            }
            catch (TimeoutException)
            {
                return null;
            }
        }, cancellationToken);
    }

    public void Dispose() => _port.Dispose();
}
