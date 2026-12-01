using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Daybook;

sealed class CloudSettingsPanel : StackPanel, IDisposable
{
    readonly YunxiaoSettings original;
    readonly ToggleSwitch enabled;
    readonly PasswordBox secret=new(){Header="个人访问令牌",CornerRadius=new CornerRadius(7)};
    readonly ComboBox project=new(){CornerRadius=new CornerRadius(7),Header="所属项目",PlaceholderText="选择项目",HorizontalAlignment=HorizontalAlignment.Stretch};
    readonly ComboBox product=new(){CornerRadius=new CornerRadius(7),Header="所属产品",PlaceholderText="选择产品",HorizontalAlignment=HorizontalAlignment.Stretch};
    readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    readonly Button retry=new(){Content="重新加载",Visibility=Visibility.Collapsed};

    CancellationTokenSource listing, options;
    bool disposed, edited, restoring;
    string orgWarning="";
    public CloudSettingsPanel(YunxiaoSettings saved,ToggleSwitch syncSwitch)
    {
        original=saved;
        enabled=syncSwitch;
        Spacing=10;
        enabled.IsOn=saved!=null;
        secret.PlaceholderText=saved==null?"粘贴个人访问令牌":"已保存，可粘贴新令牌";
        Children.Add(new Border{Height=1,Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(25,86,119,104))});
        Children.Add(secret);
        var selection=new Grid{ColumnSpacing=12};
        selection.ColumnDefinitions.Add(new ColumnDefinition());
        selection.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(product,1);selection.Children.Add(project);selection.Children.Add(product);
        Children.Add(selection);Children.Add(status);Children.Add(retry);
        enabled.Toggled+=(_,_)=>Refresh();
        secret.PasswordChanged+=(_,_)=>{edited=true;Refresh();};
        project.SelectionChanged+=(_,_)=>{
            if(project.SelectedItem is CloudProject selected){
                if(!restoring)edited=true;
                _=LoadProducts(selected);
            }
        };
        product.SelectionChanged+=(_,_)=>{if(!restoring && product.SelectedItem!=null)edited=true;};
        retry.Click+=(_,_)=>Refresh();
        Refresh();
    }
    string Token()=>secret.Password.Trim().Length>0?secret.Password.Trim():original?.Token();
    static void Stop(ref CancellationTokenSource source){
        source?.Cancel();source?.Dispose();source=null;
    }
    void Message(string message,bool canRetry=false){
        status.Text=message;
        status.Visibility=message.Length==0?Visibility.Collapsed:Visibility.Visible;
        retry.Visibility=canRetry?Visibility.Visible:Visibility.Collapsed;
    }
    void Refresh(){
        Stop(ref listing);Stop(ref options);
        project.ItemsSource=null;product.ItemsSource=null;
        project.IsEnabled=product.IsEnabled=false;
        Visibility=enabled.IsOn?Visibility.Visible:Visibility.Collapsed;
        orgWarning="";
        Message("");
        if(enabled.IsOn){
            listing=new();
            _=LoadProjects(listing.Token);
        }
    }
    async Task LoadProjects(CancellationToken ct){
        try{
            var token=Token();
            if(string.IsNullOrEmpty(token))return;
            await Task.Delay(450,ct);
            Message("正在加载项目…");
            var result=await new Yunxiao(token).Projects(ct);
            ct.ThrowIfCancellationRequested();
            orgWarning=result.Warning;
            project.ItemsSource=result.Projects;
            project.IsEnabled=result.Projects.Count>0;
            Message(result.Projects.Count==0?"没有可选择的项目。"+orgWarning:orgWarning,result.Projects.Count==0 || orgWarning.Length>0);
            var previous=result.Projects.FirstOrDefault(p=>p.Organization==original?.Target.Organization && p.Id==original.Target.Project);
            restoring=true;
            try{project.SelectedItem=previous ?? (result.Projects.Count==1?result.Projects[0]:null);}
            finally{restoring=false;}
        }catch(Exception ex){if(!ct.IsCancellationRequested)Message(ex.Message,true);}
    }
    async Task LoadProducts(CloudProject selected){
        Stop(ref options);
        options=new();
        var ct=options.Token;
        product.IsEnabled=false;product.ItemsSource=null;
        Message("正在加载所属产品…");
        try{
            var items=await new Yunxiao(Token()).Products(selected,ct);
            ct.ThrowIfCancellationRequested();
            product.ItemsSource=items;
            product.IsEnabled=items.Length>0;
            bool same=original?.Target.Organization==selected.Organization && original.Target.Project==selected.Id;
            var previous=same?items.FirstOrDefault(p=>original.Target.Fields.ContainsValue(p.Id)) : null;
            restoring=true;
            try{product.SelectedItem=previous ?? (items.Length==1?items[0]:null);}
            finally{restoring=false;}
            Message(items.Length==0?"该项目没有可选的所属产品。":orgWarning,items.Length==0 || orgWarning.Length>0);
        }catch(Exception ex){if(!ct.IsCancellationRequested)Message(ex.Message,true);}
    }
    public async Task<YunxiaoSettings> Read(CancellationToken ct){
        if(!enabled.IsOn)return null;
        if(!edited && original!=null)return original;
        if(project.SelectedItem is not CloudProject p || product.SelectedItem is not CloudProduct item)
            throw new IOException("请填入 Token，选择项目和所属产品。");
        string token=Token();
        var target=await new Yunxiao(token).Resolve(p.Organization,p.Id,item.Id,ct);
        return YunxiaoSettings.Protect(target,token);
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;
        Stop(ref listing);Stop(ref options);
    }
}
