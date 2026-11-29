<div align="center">

<img src="docs/icon.png" width="96" alt="Tiny Sticky 图标">

# Tiny Sticky

**贴在共用 Windows 机器桌面上的服务便利贴**

哪些服务在跑、哪个端口没起来、谁占着清单外的端口，抬头就能看到。

[![Release](https://img.shields.io/github/v/release/Scofieldsu/tiny-sticky)](https://github.com/Scofieldsu/tiny-sticky/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/Scofieldsu/tiny-sticky/total)](https://github.com/Scofieldsu/tiny-sticky/releases)
[![Check](https://github.com/Scofieldsu/tiny-sticky/actions/workflows/check.yml/badge.svg)](https://github.com/Scofieldsu/tiny-sticky/actions/workflows/check.yml)
![Windows 10 | 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)
![.NET Framework 4.8](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)
[![License: MIT](https://img.shields.io/github/license/Scofieldsu/tiny-sticky)](LICENSE)

[**下载 TinySticky.exe**](https://github.com/Scofieldsu/tiny-sticky/releases/latest/download/TinySticky.exe) · [功能](#功能) · [快速开始](#快速开始) · [服务清单](#服务清单) · [常见问题](#常见问题) · [自己编译](#自己编译)

<img src="docs/screenshot.png" width="528" alt="Tiny Sticky 截图：三个异常的服务排在最前面，下面是两个正常的服务和未登记的程序">

</div>

几个人共用一台 Windows 机器跑服务时，总有人要问「MinIO 是不是挂了」「8083 谁关的」「6001 是谁开的」。Tiny Sticky 每 5 秒看一次本机正在监听的 TCP 端口，对照一份服务清单，把结果写在一张置顶、半透明的便利贴上。

它只看不管：不启动、不停止任何服务，关掉便利贴也不影响清单里的后台进程。

## 功能

- **异常一眼可见**：标题栏写着「全部正常」或「N 个异常」。有问题的服务排在最前面，整行带底色，还写着从几点开始不正常。
- **逐个端口核对**：每个端口是一个小标签，没在监听的标成红色。可以再配一个健康检查地址，端口开着但服务没响应也能发现。
- **端口会变的程序也认得**：按进程名登记，它当前占着的端口都算在它名下。
- **清单外的程序也看得到**：能从别的机器连进来的排在前面；钉钉、VS Code 这类只监听本机的折成一行。点一下就能起名字，直接写进清单。
- **状态变了会提醒**：托盘弹一次气泡，托盘图标右下角的圆点跟着变成绿、橙或红。
- **给后来的人留句话**：双击标题下面那一行写提醒，机器上每个人看到的是同一句。
- **不挡事**：置顶、半透明、可以让鼠标穿过去，双击标题收成一行，有六种颜色。
- **小而干净**：单个 exe，不到 100 KB。用 Windows 自带的 .NET Framework 4.8 运行，不要管理员权限，不装成服务，除了清单里写的健康检查地址不访问任何网络。

<div align="center">

<img src="docs/themes.png" width="840" alt="收起成一行的六种颜色">

<sub>收起成一行后，总状态和提醒还在。颜色从左到右、从上到下：暖黄、薄荷、天蓝、淡紫、浅粉、米白</sub>

</div>

## 快速开始

1. 从 [Releases](https://github.com/Scofieldsu/tiny-sticky/releases/latest) 下载 `TinySticky.exe`，放在任意文件夹。程序是 64 位的，Windows 10 / 11 不用另外装运行时。
2. 双击运行，便利贴出现在屏幕右下角。一开始用的是打包在程序里的示例清单。
3. 右键 →「编辑服务清单」，用记事本改成自己的服务，保存后最多 5 秒刷新（格式见[服务清单](#服务清单)）。共用机上建议把清单放在 `C:\srv\services.json`，所有人用同一份。
4. 想每次登录自动打开：右键 →「登录时启动」。

## 操作

| 想做的事 | 怎么做 |
| --- | --- |
| 移动 | 拖标题栏 |
| 改大小 | 拖窗口边缘，字号跟着窗口一起变 |
| 收起 / 展开 | 双击「Tiny」，或双击托盘图标 |
| 写提醒 | 双击标题下面那一行，回车保存；清空后回车删除；按 Esc 或点到别处放弃 |
| 给未登记的程序起名 | 点那一行，输入名字后回车，写进当前清单 |
| 看全部未登记的程序 | 点未登记列表最后一行「另有 N 个程序…」；再点「收起」，窗口回到原来的高度 |
| 翻看 | 内容比窗口高时用滚轮 |
| 换颜色、透明度，置顶，穿透点击 | 右键 |
| 编辑清单、复位到右下角、登录时启动 | 右键 |
| 关掉穿透点击 | 穿透打开后鼠标点不到窗口，从托盘图标右键关掉 |

右键菜单最下面有当前清单的位置和版本号。

## 状态说明

| 状态 | 意思 |
| --- | --- |
| 正常（绿） | 清单里的端口都在监听，健康检查也通过 |
| 部分异常（橙） | 清单里的端口只有一部分在监听 |
| 未启动（红） | 清单里的端口一个都没在监听 |
| 无响应（红） | 端口都在监听，但健康检查连续两次失败 |
| 后面带「仅本机」 | 只监听 127.0.0.1，别的机器连不进来 |
| 未登记 | 有程序在监听端口，但清单里没有它 |

标题栏的总状态：全部正常是绿色；只有「部分异常」时是橙色；有未启动或无响应的服务时是红色。起始时间（「09:12 起」）是便利贴自己记的，它开着的时候才记得住。

### 未登记的程序

<img src="docs/unregistered.png" width="440" align="right" alt="展开后的未登记列表，只监听本机的程序带「仅本机」标记">

不在清单里、但正在监听端口的程序列在最下面，同一个程序的端口合成一行。读不到进程名的受保护系统进程不显示。

能从别的机器连进来的排在前面，最多显示 6 个。只监听本机的（钉钉、VS Code 这类桌面软件）折成一行「另有 N 个程序只监听本机」，点开后就是这张图的样子，每个带「仅本机」标记。

点某一行输入名字后回车，就把它写进当前清单。写进去的规则：

- 49152 以上是系统随手分配的临时端口，不写死。
- 这个程序还有固定端口的，只登记固定端口，其余端口按进程名算在它名下。
- 只有临时端口的，整项按进程名登记。
- python、node、java 这类很多程序共用的名字，不按进程名登记。

<br clear="right">

## 服务清单

按这个顺序找，找到就用：

1. `C:\srv\services.json`：共用机上大家共用的一份
2. exe 旁边的 `services.json`
3. 打包在程序里的默认清单，也就是仓库根目录的 [`services.json`](services.json)

窗口最底下写着当前用的是哪一份。清单是一个 JSON 数组，每项是一个服务：

```json
[
  {
    "name": "MinIO",
    "health": "http://127.0.0.1:9000/minio/health/live",
    "ports": [
      { "port": 9000, "label": "API" },
      { "port": 9001, "label": "控制台" }
    ]
  },
  {
    "name": "DeepSeek Harness",
    "process": "DeepSeek Harness"
  }
]
```

| 字段 | 必填 | 说明 |
| --- | --- | --- |
| `name` | 是 | 显示的名字 |
| `ports` | `ports` 和 `process` 至少写一个 | 端口列表。`port` 是端口号，`label` 是标签上的小字，可以不写 |
| `process` | | 进程名，不带 `.exe`，不区分大小写。给端口每次启动都会变的程序用 |
| `health` | 否 | 健康检查地址。端口都在监听时才去访问，超时约 1 秒，返回 2xx 或 3xx 算通过 |

写了 `process` 的服务，只要这个进程在监听就算正常，它当前占着的端口都列在名字后面。同时写了 `ports` 的，以 `ports` 判断状态，这个进程的其他端口也算在它名下。

不要给 python、node、java、dotnet 这类很多程序共用的进程写 `process`，否则所有同名进程的端口都会算到这一项上。

## 常见问题

**要管理员权限吗？**
不要。扫描用普通用户权限就能完成。

**会启动或停止我的服务吗？**
不会。它只看端口，关掉便利贴对清单里的后台进程没有影响。

**下载后 Windows 提示「Windows 已保护你的电脑」？**
exe 没有代码签名。点「更多信息」，再点「仍要运行」。

**清单改坏了会怎样？**
窗口里会用红字写出哪里不对，例如「清单无法解析：…」。改好保存后，下一次检测就恢复。

**能不能装成 Windows 服务，开机就跑？**
不能。服务会话里画不出窗口。用右键菜单里的「登录时启动」，它会在「启动」文件夹里放一个快捷方式。

**能开几个？**
每个登录的用户一个。再运行一次 exe，只会把已经打开的那张调到前面。

**设置和提醒存在哪？**
位置、大小、颜色和透明度存在 `%APPDATA%\TinySticky\window.json`，每人一份。提醒同时写进 `C:\ProgramData\TinySticky\note.txt`、`C:\srv\sticky-note.txt` 和 exe 旁边的 `note.txt`，读的时候取最新的一份，所以大家看到的是同一句。出错时的日志在 `%APPDATA%\TinySticky\error.log`。

## 自己编译

需要 Visual Studio 2022（含 MSBuild），不从网上拉包。在项目目录执行：

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

产物在 `dist\TinySticky.exe`（这个目录被 git 忽略），旁边会带上一份 `services.json`。本机和 GitHub Actions 用的是同一份 `build.ps1`。版本号默认取 `git describe`，发布时流水线用 `-Version` 传入 tag 名，例如 `build.ps1 -Version v0.3.0`。

`TinySticky.exe` 是窗口程序，PowerShell 不会等它跑完；后面接 `| Out-Host`，`$LASTEXITCODE` 才是它的退出码：

```powershell
dist\TinySticky.exe --self-test | Out-Host; $LASTEXITCODE
dist\TinySticky.exe --scan | Out-Host
dist\TinySticky.exe --snapshot dist\preview.png | Out-Host
```

| 命令 | 作用 |
| --- | --- |
| `--self-test [报告路径]` | 跑自测，全部通过时退出码为 0 |
| `--scan [报告路径]` | 把本机的识别结果打到控制台，不打开窗口 |
| `--snapshot [图片路径] [选项]` | 用固定的样例数据画一张图，每种状态都有，每台机器画出来都一样 |
| `--write-icon [路径]` | 重新画图标。路径以 `.png` 结尾时输出 256×256 的 PNG，否则输出 `.ico` |

`--snapshot` 的选项：`--live` 改用本机实时扫描；`--theme` 换颜色（`yellow`、`mint`、`sky`、`lilac`、`blush`、`sand`）；`--collapsed` 收起成一行；`--all` 展开全部未登记的程序；`--scale` 是放大倍数，1 到 3。

README 里的图都是 `--snapshot --scale 2` 画的。改了界面，重新编译后运行下面这行，`docs\` 下的图会全部重画：

```powershell
powershell -ExecutionPolicy Bypass -File docs\screenshots.ps1
```

exe 的图标是 `src\app.ico`，由 `src\IconArt.cs` 画出来。改了画法后运行 `dist\TinySticky.exe --write-icon src\app.ico | Out-Host` 重新生成，再编译一次。

## 发布

exe 不放进 git 仓库。推送 `v` 开头的 tag（例如 `v0.3.0`）后，GitHub Actions 在 Windows 上编译、跑自测，通过后把 exe 和 `services.json` 发到这个 tag 的 Release。

推送到任何分支或开 PR 时，Check 工作流会编译、跑自测并截一张样例图，图在这次运行的 artifact 里。

## 许可证

[MIT](LICENSE)。可以随意使用、修改和分发，保留版权声明即可。
