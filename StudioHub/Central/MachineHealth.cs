using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Briefcase.Central;

internal sealed class MachineHealth
{
    [DllImport("kernel32.dll")]
    static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    [StructLayout(LayoutKind.Sequential)]
    struct Memory
    {
        public uint Size,Load;
        public ulong Total,Available,Page,PageAvailable,Virtual,VirtualAvailable,Extended;
    }
    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx(ref Memory memory);
    long lastIdle,lastTotal;

    internal async Task<(float? Cpu,float? Memory,string Model)> Read(HttpClient http,CancellationToken stop)
    {
        float? cpu=null,memory=null;
        if(OperatingSystem.IsWindows())
        {
            if(GetSystemTimes(out long idle,out long kernel,out long user))
            {
                var total=kernel+user;
                if(lastTotal>0 && total>lastTotal)
                    cpu=Math.Clamp(100f*(1f-(float)(idle-lastIdle)/(total-lastTotal)),0,100);
                lastIdle=idle;
                lastTotal=total;
            }
            Memory m=new(){Size=(uint)Marshal.SizeOf<Memory>()};
            if(GlobalMemoryStatusEx(ref m)) memory=m.Load;
        }
        var ollama="Offline";
        try
        {
            using var result=JsonDocument.Parse(await http.GetStringAsync("http://127.0.0.1:11434/api/tags",stop));
            if(result.RootElement.TryGetProperty("models",out var models))
                ollama=models.EnumerateArray().Any(m=>m.TryGetProperty("name",out var name) && name.GetString()=="qwen3.5:4b")
                    ? "Online" : "Model missing";
        }
        catch(Exception e) when(e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { }

        stop.ThrowIfCancellationRequested();
        return (cpu,memory,ollama);
    }
}
