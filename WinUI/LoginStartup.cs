using System;
using Microsoft.Win32;

namespace Daybook;
internal static class LoginStartup {
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Entry="Shiji";
    public const string Argument="--startup";
    public static string Command=>$"\"{Environment.ProcessPath}\" {Argument}";

    public static string Read(){
        using var key=Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(Entry) as string;
    }
    public static void Write(string command){
        if(command==null){
            using var existing=Registry.CurrentUser.OpenSubKey(RunKey,true);
            existing?.DeleteValue(Entry,false);
        }else{
            using var key=Registry.CurrentUser.CreateSubKey(RunKey);
            key.SetValue(Entry,command,RegistryValueKind.String);
        }
    }
}
