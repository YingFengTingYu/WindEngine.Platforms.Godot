# 使用 Godot 发布 WindEngine 游戏

Windows x64 宿主使用 Godot 4.8 RC1 .NET 的 Compatibility 渲染器。游戏沿用 WindEngine 的 `App`、资源包和存档接口。Godot 用 `RenderingServer` 提交 2D 绘制，用 `ArrayMesh` 和空间着色器绘制 3D 网格。当前发行预设和独立 Player 验收覆盖 Windows x64。

## 准备 WindEngine

使用 [WindEngine](https://github.com/YingFengTingYu/WindEngine) 的 `548ae6d` 或包含同等宿主接口的更新版本。默认将两个仓库克隆到同一父目录，核心仓库的目录名为 `WindEngine`。如果核心仓库位于其他位置，在运行构建命令或启动编辑器前将 `WindEngineSourceRoot` 环境变量设为该仓库的绝对路径。

## 构建示例

安装 .NET 10 SDK 或兼容的更新版本、Godot 4.8 RC1 .NET 编辑器和同版本的 .NET Windows 导出模板。将环境变量 `GODOT4` 设为编辑器可执行文件路径，或把编辑器路径作为 `-Godot` 参数传入。在本仓库根目录使用 PowerShell 7 执行。

```powershell
./build/publish-godot.ps1 -Verify
```

输出位于 `artifacts/godot-player/`。分发整个目录，玩家从 `Hello.exe` 启动。脚本把游戏生成的目录和 bundle 打成一份 `Game.content`，与可执行文件并排放置。Godot 的场景和游戏自带的 Godot 着色器由导出器写进 PCK。在编辑器内运行时，宿主使用构建步骤生成的 `BuildData/Game.content`。

## 接入游戏

参考 [Hello.Godot](samples/Hello.Godot)。Godot C# 项目引用游戏客户端及 `WindEngine.Platforms.Godot`，导入 [Godot.Export.targets](build/Godot.Export.targets)，并保留与项目同名的解决方案供编辑器导出。在主场景的 `Node2D` 中创建 `GodotGameHost`，传入游戏的逻辑宽高和 `App` 工厂，并转发帧更新、输入、通知和退出事件。游戏默认使用该 Godot 项目的 `user://` 保存进度。

运行 `./build/publish-godot.ps1 -Project ./MyGame/MyGame.csproj -Output ./artifacts/my-game/MyGame.exe` 即可导出。通用脚本的 `-Verify` 用于实现了示例验收协议的 Player。游戏可以在自己的发布脚本中启动导出产物并检查实际玩法。

同一目标上连续提交的 3D 网格共享深度缓冲。需要互相遮挡的模型应连续绘制，然后绘制 2D 界面。如果在两组模型之间插入 2D 绘制，后续模型使用新的深度缓冲，按提交顺序覆盖界面。

麦克风采集需要在游戏的项目设置中启用 `audio/driver/enable_input`。宿主用静音总线上的 `AudioEffectCapture` 读取输入，经 `App.Microphone` 提供单声道 PCM16。

## 为 WindFX 提供 Godot 着色器

对带有 shader 的每个 WindFX pass，在 Godot 游戏项目中提供 `res://WindEngine/Effects/<Effect>/<Technique>/<Pass>.gdshader`。名称和大小写与 bundle 一致。宿主优先使用游戏里的文件，再查找宿主程序集内置的同名实现。内置的 [Spine 双色着色器](src/platforms/WindEngine.Platforms.Godot/Shaders/Effects/SpineTwoColor/Default/TwoColor.gdshader) 对应 `SpineTwoColor/Default/TwoColor`。

多附件效果在片元着色器中声明 `uniform int wind_output;`，按从零开始的编号输出相应颜色。Compatibility 渲染器为每个附件分别执行一次绘制。额外采样纹理使用与 WindFX 参数同名的 `sampler2D`。[示例](samples/Hello.Godot/WindEngine/Effects/TwoTargets/Default/Sample.gdshader)

2D 效果使用 `canvas_item`，输入纹理来自 `TEXTURE`，顶点色使用预乘 alpha。通过 `uniform vec4 wind_constants[16]` 读取 WindFX pass 的常量。需要支持 Multiply、Screen 或 SourceAlphaDestinationAlpha 时，在 `fragment()` 最后保留一行 `// WIND_COMPOSITE` 供宿主插入目标颜色混合。

发布脚本会检查本次 `Game.content` 中的效果。缺少对应文件时，构建会列出效果、technique、pass 和预期资源路径。运行时首次请求缺失的 pass 也会写出警告。
