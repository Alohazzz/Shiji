using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using Forms = System.Windows.Forms;

namespace Daybook;
public sealed record Hotkey(uint Modifiers,uint Key) {
    public static readonly (uint Value,string Text)[] ModifiersList={
        (3,"Ctrl + Alt"),(6,"Ctrl + Shift"),(5,"Alt + Shift"),(7,"Ctrl + Alt + Shift"),(2,"Ctrl"),(1,"Alt")
    };
    public static readonly uint[] Keys=Enumerable.Range('A',26).Concat(Enumerable.Range('0',10)).Concat(Enumerable.Range(112,12)).Select(n=>(uint)n).ToArray();
    public static string KeyName(uint n)=>n>=112?"F"+(n-111):((char)n).ToString();
    public bool Valid=>ModifiersList.Any(m=>m.Value==Modifiers) && Keys.Contains(Key);
    public override string ToString()=>ModifiersList.First(m=>m.Value==Modifiers).Text+" + "+KeyName(Key);
}
sealed record ShortcutPair(Hotkey Capture,Hotkey Journal);
sealed class Shortcuts : Forms.NativeWindow, IDisposable {
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint window,int id);
    readonly Action<bool> open;
    readonly string path=Path.Combine(Notes.Root,"shortcuts.json");
    readonly Dictionary<Hotkey,int> bindings=new();
    public static readonly ShortcutPair Defaults=new(new(3,'N'),new(3,'J'));
    public ShortcutPair Current { get; private set; }=Defaults;
    public string Warning { get; private set; }="";
    public Shortcuts(Action<bool> open) {
        this.open=open;
        CreateHandle(new Forms.CreateParams { Parent=new IntPtr(-3) });
        try{
            if(File.Exists(path)){
                var saved=JsonSerializer.Deserialize<ShortcutPair>(File.ReadAllText(path));
                Validate(saved);
                Current=saved;
            }
        }catch(Exception){Warning="快捷键设置读取失败，已使用默认键位。";}
        foreach(var key in new[]{Current.Capture,Current.Journal}){
            try{Register(key);}catch(InvalidOperationException ex){Warning+=ex.Message;}
        }
    }
    static void Validate(ShortcutPair pair){
        if(pair?.Capture?.Valid!=true || pair.Journal?.Valid!=true)throw new ArgumentException("请选择有效的快捷键。");
        if(pair.Capture==pair.Journal)throw new ArgumentException("录入与回看需要不同的快捷键。");
    }
    void Register(Hotkey key){
        int id=1;
        while(bindings.ContainsValue(id))id++;
        if(!RegisterHotKey(Handle,id,key.Modifiers|0x4000,key.Key))throw new InvalidOperationException(key+" 无法注册，请换一组键位。");
        bindings.Add(key,id);
    }
    void Unbind(Hotkey key){UnregisterHotKey(Handle,bindings[key]);bindings.Remove(key);}
    public void Apply(ShortcutPair next){
        Validate(next);
        var wanted=new[]{next.Capture,next.Journal};
        var added=new List<Hotkey>();
        try{
            foreach(var key in wanted.Where(k=>!bindings.ContainsKey(k))){Register(key);added.Add(key);}
            Notes.Write(path,JsonSerializer.Serialize(next));
        }catch{foreach(var key in added)Unbind(key);throw;}
        Current=next;
        foreach(var old in bindings.Keys.Except(wanted).ToArray())Unbind(old);
    }
    protected override void WndProc(ref Forms.Message m) {
        if(m.Msg!=0x0312){base.WndProc(ref m);return;}
        int id=m.WParam.ToInt32();
        if(bindings.TryGetValue(Current.Capture,out var capture) && id==capture)open(false);
        else if(bindings.TryGetValue(Current.Journal,out var journal) && id==journal)open(true);
    }
    public void Dispose(){foreach(var key in bindings.Keys.ToArray())Unbind(key);DestroyHandle();}
}
