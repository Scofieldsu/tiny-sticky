# Tiny Sticky

共用 Windows 机器上的一张便利贴。它每隔几秒看一次本机正在监听的 TCP 端口，对照服务清单，标出哪些服务在跑、哪些端口不在清单里。

窗口置顶、半透明，跟着当前登录用户走。清单里登记的后台进程不受它开关的影响。

## 运行

从 [Releases](https://github.com/Scofieldsu/tiny-sticky/releases) 下载 `TinySticky.exe`。Windows 10 / 11 自带 .NET Framework 4.8，不用另外安装运行时。程序是 64 位的。

exe 不放进 git 仓库。推送 `v` 开头的 tag（例如 `v0.1.0`）后，GitHub Actions 会编译、跑自测，并把 exe 发到这个 tag 的 Release。

窗口上分三块：

| 状态 | 含义 |
| --- | --- |
| 正常 | 清单里的端口都在监听，健康检查也通过 |
| 未启动 / 部分异常 / 无响应 | 清单里有这项服务，但端口没人听，或只听了一部分，或健康检查失败 |
| 未登记 | 有程序在听端口，但清单里没有。系统进程不显示 |

标题栏第一行左边是总状态（全部正常 / N 个异常），右边是上次检测的时间；收起后也能看到。第二行是给这台机器的提醒：双击那一行写下要给后来的人看的话，回车保存，清空后回车就删掉，点到别处或按 Esc 就放弃。

有问题的服务排在最前面，整行带底色，右边写着从几点起不正常（便利贴开着时才记得住）。每个端口是一个小标签，没在监听的标成红色。服务状态一变，托盘会弹一次提醒，托盘图标右下角的圆点跟着变成绿、橙或红。

拖标题栏可以移动，拖窗口边缘可以改大小，字号会跟着窗口变。内容比窗口高时用滚轮翻。双击「Tiny」收成一行。窗口最底下写着当前用的是哪份清单。右键可以换浅色、改透明度、置顶、穿透点击、编辑清单，以及设成登录时启动；菜单最下面有操作说明和版本号。穿透打开后鼠标会穿过窗口，从托盘图标右键可以关掉。

未登记的程序里，能从别的机器连进来的排在前面，最多显示 6 个；只监听本机的（钉钉、VS Code 这类桌面软件）折成一行「另有 N 个程序只监听本机」，点开看全部，再点「收起」窗口回到原来的高度。

未登记的一行可以点开改名字，回车后写进当前清单。49152 以上是系统随手分配的临时端口，不会写死进清单：这个程序还有固定端口的，只登记固定端口，其余端口按进程名算在它名下；只有临时端口的，整项按进程名登记。python、node、java 这类很多程序共用的名字不按进程名登记。

位置、大小、颜色和透明度记在 `%APPDATA%\TinySticky\window.json`，每人一份。

## 服务清单

按这个顺序读取，读到就停：

1. `C:\srv\services.json` — 共用机上的一份
2. exe 旁边的 `services.json`
3. 打进程序里的默认清单

默认清单是仓库根目录的 [`services.json`](services.json)。改的是名字、端口和健康检查地址，例如：

```json
{
  "name": "MinIO",
  "health": "http://127.0.0.1:9000/minio/health/live",
  "ports": [
    { "port": 9000, "label": "API" },
    { "port": 9001, "label": "控制台" }
  ]
}
```

端口每次启动都会变的程序（比如 DeepSeek Harness）不要写死端口，用 `process` 按进程名登记：

```json
{
  "name": "DeepSeek Harness",
  "process": "DeepSeek Harness"
}
```

写了 `process` 的服务，只要这个进程在监听就算正常，它当前占着的端口都列在下面。同时写了 `ports` 的，以 `ports` 判断状态，这个进程的其他端口也算在它名下。不要给 python、node 这类通用程序写 `process`，否则所有同名进程的端口都会算到这一项上。

健康检查返回 2xx 或 3xx 算通过，连续两次失败才标成无响应。保存后最多等 5 秒就会刷新。

## 编译

在项目目录执行：

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

产物在 `dist\TinySticky.exe`（这个目录被 git 忽略），旁边会带上一份 `services.json`。本机和 GitHub Actions 用的是同一份 `build.ps1`。编译需要 Visual Studio 2022（含 MSBuild），不从网上拉包。

版本号默认取 `git describe`，发布时流水线用 `-Version` 传入 tag 名，例如 `build.ps1 -Version v0.3.0`。exe 的图标是 `src\app.ico`，由程序自己画出来；改了 `src\IconArt.cs` 之后运行 `dist\TinySticky.exe --write-icon src\app.ico | Out-Host` 重新生成，再编译一次。

检查逻辑是否还对：

```powershell
dist\TinySticky.exe --self-test | Out-Host; $LASTEXITCODE
dist\TinySticky.exe --scan | Out-Host
dist\TinySticky.exe --snapshot dist\preview.png | Out-Host
```

`TinySticky.exe` 是窗口程序，PowerShell 不会等它跑完；后面接 `| Out-Host`，`$LASTEXITCODE` 才是它的退出码。`--scan` 把当前机器的识别结果打到控制台，不打开窗口。`--snapshot` 默认用固定的样例数据画图，每种状态都有，每台机器画出来都一样；加 `--live` 改用本机实时扫描。

推送到任何分支或开 PR 时，GitHub Actions 的 Check 会编译、跑自测并截一张样例图，图在这次运行的 artifact 里。
