# Android 工程

`build/` 是 Godot 的 Gradle 工程根目录。自定义的 `GodotApp.java` 负责挖孔和按键导航留边。重新安装整个 Android 构建模板会覆盖这个文件，升级模板时请合并并检查差异。

## 首次检出

1. 使用与 `.build_version` 匹配的 Godot .NET 编辑器和导出模板，设置本机 JDK 与 Android SDK。
2. 在仓库根目录执行 `./android/restore-template-libs.ps1`。脚本仅从本机 `android_source.zip` 补齐缺失的 Debug、Release AAR。非默认位置可传 `-TemplateZip <文件路径>`。
3. 在 Godot 的 Android 导出预设中使用本机签名配置。密钥和密码只留在本机。通过 Godot 导出 APK，让编辑器生成变体清单、图标、游戏资源和 .NET 运行库。

## 真机检查

冷启动后检查主菜单、新建游戏、移动、长按检视、双指缩放、暂停与返回、后台保存和重新读档。横竖屏分别检查顶部经验条和背包布局。按键导航时应给按键留位，手势导航不额外留边。用 `adb logcat -s HPD godot` 查看系统留边和启动异常。
