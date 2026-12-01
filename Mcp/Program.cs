using System.IO.Pipes;
using Daybook;

using var pipe = new NamedPipeClientStream(".", McpEndpoint.PipeName, PipeDirection.InOut,
    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
try
{
    await pipe.ConnectAsync(2000);
    var input = Console.OpenStandardInput().CopyToAsync(pipe);
    var output = pipe.CopyToAsync(Console.OpenStandardOutput());
    await await Task.WhenAny(input, output);
    return 0;
}
catch (TimeoutException)
{
    Console.Error.WriteLine("请打开拾记，并在托盘设置中启用 MCP 服务。");
    return 1;
}
catch (IOException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
