using System.Diagnostics;
using System.Text.Json;
if(args.Contains("--child")) { await Task.Delay(TimeSpan.FromSeconds(60));return; }
Console.Out.Write(new string('O',131072));Console.Out.Flush();
Console.Error.Write("RUNE_STDERR_PRESERVED\n"+new string('E',131072));Console.Error.Flush();
var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--child") {UseShellExecute=false,CreateNoWindow=true})!;
var pidFile=Environment.GetEnvironmentVariable("RUNE_COMPILER_PID_FILE");
if(pidFile is not null)File.WriteAllText(pidFile,JsonSerializer.Serialize(new {pids=new[]{Environment.ProcessId,child.Id},temporaryDirectory=Path.GetDirectoryName(args[^1])}));
await Task.Delay(TimeSpan.FromSeconds(60));
