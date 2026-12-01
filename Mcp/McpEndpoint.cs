using System.IO.Pipes;
using System.Security.Principal;

namespace Daybook;

internal static class McpEndpoint
{
    internal static string PipeName => "Shiji.Mcp." + WindowsIdentity.GetCurrent().User!.Value;
}
