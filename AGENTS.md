# Tiny Sticky 协作规约

改这个仓库之前先读 [README.md](README.md)。程序是一张给共用 Windows 机看的便利贴，不是服务管理器。

## 名字

项目叫 tiny-sticky。程序、命名空间、互斥量、配置目录都叫 TinySticky。窗口和托盘上写 Tiny。不要再使用改名之前的旧名字。

## 可以改什么

- 界面、扫描和清单解析在 `src\`。语言停在 C# 10，目标是 .NET Framework 4.8、x64、WinForms。不要引入 NuGet，也不要改成 .NET 6 以上，否则这台机器上现成的编译器和运行时对不上。
- 只通过 `build.ps1` 打包。它会把根目录的 `services.json` 写进 `src\EmbeddedJson.cs`、把版本号写进 `src\BuildInfo.cs`，再调用 csc。这两个是生成文件，不要手改。
- `src\app.ico` 由 `src\IconArt.cs` 画出来。改了图标画法就运行 `dist\TinySticky.exe --write-icon src\app.ico | Out-Host` 重新生成并提交，不要用别的工具改这个文件。
- `docs\` 下的 png 是 README 的配图，由 `docs\screenshots.ps1` 调用 `--snapshot --scale 2` 画出来。改了窗口上的字、排版或颜色，就重新编译、运行这个脚本，把新图和代码一起提交；不要用手工截图替换。
- 界面文案用中文。默认宽约 480，高度包住内容，可以拖边缘改大小，放不下时用滚轮翻。除了右键「异常通知」→「通知设置…」打开的那一个窗口（`src\NotifyForm.cs`），不要再加第二块窗口或设置页。
- 异常通知的判定和消息文字在 `src\Alerts.cs`，钉钉签名、Teams 卡片和发请求在 `src\Webhooks.cs`，发送权、进度和重试在 `src\Notifier.cs`。`StickyForm.cs` 只接菜单、打开设置窗口和每轮扫描后的 `OnBoard`，不要把通知逻辑写进去。设置窗口的预览和 README 的消息样例都用 `Webhooks` 生成的文字，不要另写一份。
- 默认清单只登记这台机器上长期开着的服务。临时端口让扫描落到「未登记」，不要为了少一行字把它们写进清单。端口每次启动都会变的程序用 `process` 按进程名登记，不要写死端口；不要给 python、node 这类通用程序写 `process`。

## 不要改什么

- 便利贴跑在当前登录用户的桌面里。不要把它注册成 Windows 服务，服务会话里画不出这个窗口。
- 扫描用普通用户权限就能完成。不要为了读进程命令行要求管理员。
- 读不到名字的进程（受保护的系统进程）不要显示成「未登记」。清单里的端口即使进程名读不到，也要算在对应服务上。
- 健康检查只打 `services.json` 里写的地址，超时保持在 1 秒左右，失败只改那一行的状态。便利贴上要连续两次失败才标成无响应，`--scan` 只看一次。
- 除了健康检查地址和 `notify.json` 里填的钉钉、Teams 地址，不访问任何网络。
- `notify.json` 里有机器人地址和密钥，不准提交进仓库，也不要打包进 exe；文档和自测里只用假的示例值。
- 推送靠便利贴自己发，至少要有一张开着。不要为了「没人登录也能推」改成 Windows 服务或计划任务。一台机器上只有拿到 `C:\ProgramData\TinySticky\notify.lock` 的那张发，不要绕过它。

## 改完要验证

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
dist\TinySticky.exe --self-test | Out-Host; $LASTEXITCODE
```

`--self-test` 必须退出码为 0。exe 是窗口程序，不接 `| Out-Host` 的话 PowerShell 不等它退出，看到的退出码不算数；流水线里也一样。改了窗口上的字或排版，再跑一次 `dist\TinySticky.exe --snapshot dist\preview.png | Out-Host`，看图，不要只看编译通过。改了通知设置窗口或消息文字，用 `--snapshot dist\notify.png --notify` 和 `--snapshot dist\messages.png --messages` 看图。`--snapshot` 默认用固定样例数据，每种状态都有；要看本机实况加 `--live`。

`dist\TinySticky.exe` 是打包结果，不要提交。`*.exe` 和 `dist/` 已在 `.gitignore` 里。

发布只走 tag：推送 `v*`（例如 `v0.1.0`）后，`.github/workflows/release.yml` 在 Windows 运行器上执行 `build.ps1 -Version <tag>`，通过自测后把 exe 发到 GitHub Release。推送分支和 PR 由 `.github/workflows/check.yml` 编译、自测、截样例图。不要在流水线里另写一套编译命令。
