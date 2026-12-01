using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Daybook;

public sealed partial class MainWindow
{
    YunxiaoSettings cloud;
    readonly HashSet<string> syncing=new(StringComparer.OrdinalIgnoreCase);

    async Task SyncTodo(string path,CloudTodo task)
    {
        if(!syncing.Add(path))return;
        pending++;
        try{
            if(cloud==null || cloud.Target.Organization!=task.Target.Organization)
                throw new IOException("请在设置中配置此任务所属组织的令牌。");
            await new Yunxiao(cloud.Token()).Sync(path,task);
        }catch(Exception ex){Notify("待办已保存，可在回看页重试同步。"+ex.Message);}
        finally{
            syncing.Remove(path);
            pending--;
            if(quitRequested && pending==0)ExitNow();
            else if(reading && AppWindow.IsVisible)ShowDay();
        }
    }

    async Task ChangeCompletion(string path,bool done,CloudTodo task)
    {
        if(dialogOpen || syncing.Contains(path) || task.Pending)return;
        if(done){
            dialogOpen=true;
            try{
                var hours=new TextBox{Header="本次实际工时（小时）",PlaceholderText="例如 1.5"};
                var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="完成待办",Content=hours,
                    PrimaryButtonText="完成",CloseButtonText="取消",DefaultButton=ContentDialogButton.Primary,IsPrimaryButtonEnabled=false};
                decimal value=0;
                hours.TextChanged+=(_,_)=>dialog.IsPrimaryButtonEnabled=decimal.TryParse(hours.Text,NumberStyles.AllowDecimalPoint,
                    CultureInfo.CurrentCulture,out value) && value>0;
                if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
                task.Hours=value;
                task.WorkDate=DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                task.EffortKey=Guid.NewGuid().ToString("N");
            }finally{dialogOpen=false;}
        }
        task.Desired=done?task.Target.Done:task.Target.Active;
        task.Pending=true;
        task.Save(path);
        await SyncTodo(path,task);
    }
}
