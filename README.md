# Dev Launcher WinForms

独立的 C# WinForms 服务管理面板。可管理本地服务、查看 TCP 监听端口和实时日志，也支持系统托盘、开机自启、服务保活和面板守护。

## 构建与运行

运行 `build.bat`，生成 `dist\DevLauncher.WinForms.exe`。脚本使用 Windows 自带的 .NET Framework C# 编译器。
也可在 Visual Studio 中打开 `DevLauncher.WinForms.csproj`，使用 .NET Framework 4.8 目标框架构建。

另一台电脑可直接运行单个 EXE，需要 Windows 和 .NET Framework 4.8。
如果托盘日志显示 Windows 拒绝访问，可将 EXE 放到普通用户目录后，从资源管理器双击运行。
也可在构建时指定输出目录。

```bat
build.bat "%LOCALAPPDATA%\DevLauncher"
```

## 配置服务

首次启动时，点击「导入配置」选择已有的 `config.json` 或 `config.winforms.json`。
也可导入本项目的 `config.example.json`，根据目标电脑上的实际服务路径编辑后再启动。
面板会把修改保存到 EXE 同目录的 `config.winforms.json`，相对路径也以该目录为基准。
