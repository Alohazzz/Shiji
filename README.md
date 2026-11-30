# 拾记 · Shiji

拾记是一款 Windows 11 桌面便签。快捷键呼出居中的磨砂输入框，写完按 Esc 收起，内容按天存到本机。

![拾记图标](WinUI/Assets/DayNote.png)

## 使用

从 [Releases](https://github.com/Alohazzz/Shiji/releases) 下载 Windows x64 压缩包，完整解压后运行 **Shiji.exe**。此轻量版本使用系统共享的 **.NET 8 Desktop Runtime x64** 和 **Windows App Runtime 1.8 x64**。

| 操作 | 默认方式 |
| --- | --- |
| 快速录入 | Ctrl + Alt + N |
| 切换普通便签和待办 | 录入时按 Tab |
| 保存并收起 | Esc |
| 按日回看 | Ctrl + Alt + J |
| 切换前一天、后一天 | 回看时按 Alt + ← 或 Alt + → |

回看页支持筛选待办、勾选完成、置顶和拖动。右键托盘图标进入「设置」可修改两组全局快捷键，也可开启「开机自启动」。开启后登录时会静默进入托盘。

便签以 Markdown 文件保存在 `%LOCALAPPDATA%\DayNote\便签`，沿用早期版本的数据目录。已配置兼容模型接口的老版本用户，保存时仍会向原接口发送正文进行整理。

## 从源码构建

在 Windows x64 上安装支持 .NET 8 的 .NET SDK，执行：

```powershell
dotnet publish WinUI/Shiji.csproj -c Release -o dist/Shiji-win-x64
.\dist\Shiji-win-x64\Shiji.exe
```
