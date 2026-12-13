Gemini Power & Data Hubs Advanced 3 - 原生 ASCOM 驱动（简体中文版）
=====================================================================

适用于 Gemini AstroPower & Data Hubs Advanced 3 的 ASCOM 开关（Switch）驱动和环境（ObservingConditions）驱动。
NINA（或任何 ASCOM 程序）直接加载本驱动；点击“连接”时打开 COM 端口，“断开”时关闭。没有后台程序或服务。

开关：USB A-F、DC1-DC5、两路防露加热带（自动/手动，0-100 %）、电压、电流、功率、镜头温度和露点余量。
环境：来自集线器 AHT20 传感器的环境温度、湿度和露点。

系统要求
  * Windows 10 或 11（64 位）
  * ASCOM 平台 6.6 或更高版本（https://ascom-standards.org）
  * 集线器通过 USB 连接（在电脑上显示为 COM 端口）

在 NINA 中使用
  1. 设备 > 开关 > 选择“Gemini Power & Data Hubs Advanced 3（中文原生驱动）”。
  2. 点击齿轮图标，选择集线器的 COM 端口（或点击“查找集线器”），确定，然后连接。
  3. 可选：设备 > 天气 > “Gemini Power & Data Hubs Advanced 3 环境（中文原生驱动）”。

连接后会出现实时状态窗口，显示电压、电流、温度、各输出和加热带。
可以切换 °C / °F，双击输出可开关，加热带处于手动模式时可拖动功率条。

重命名输出口
  在状态窗口中右键点击 USB / DC 输出口或加热带名称 > 重命名...（最多 14 个字符）。
  右键点击输出口 > 锁定：窗口将忽略对它的双击（圆点变为挂锁图标）。
  锁定仅影响窗口，不影响 ASCOM / NINA 的开关操作。
  也可以在 设置 >“开关名称”中输入。留空则使用默认名称。NINA（连接时读取开关名称，更改后请重新连接）
  和 Gemini Hub Control 程序使用相同的名称。

将防露端口用作普通开关
  新增两个开关“DEW6 开关”和“DEW7 开关”（编号 20 和 21）：开 = 开关模式且通电，关 = 开关模式且断电。
  将“DEWn 自动”设为开，或设置“DEWn 功率 %”，可使端口恢复为加热带使用。状态窗口中：右键点击 DEW 标签 > 开关（普通开/关）；
  双击开/关按钮切换（会先确认）。右键点击 DEW 名称 > 锁定，可禁止在窗口中更改（不影响 ASCOM / NINA）。

找回状态窗口
  有程序连接时，驱动会在 Windows 通知区域（时钟旁边，可能在 ^ 箭头下）显示一个小星芒图标。状态窗口的 X 按钮只会将其隐藏。
  双击该图标，或右键 > 显示状态窗口，即可恢复，不会断开连接。图标菜单还提供 设置... 和 °C/°F 切换。
  设置 >“关闭实时窗口时隐藏到托盘图标”（默认开启）：关闭后，X 会关闭窗口，图标仍可将其找回。
  取消勾选“显示实时状态窗口”将同时移除窗口和图标。

设置
  开始菜单 >“Gemini 集线器驱动设置”，或 NINA 中的齿轮图标 / ASCOM 选择器的“属性”按钮。
  设置和日志保存在 %LOCALAPPDATA%\GeminiHubAscomCN。

数据记录（CSV）
  设置 >“数据记录（CSV）：每 N 秒记录一行”（默认关闭）会将环境温度、湿度、露点、镜头温度、镜头与露点之差、镜头与环境之差、
  两路加热带数值以及电压/电流/功率写入日志文件夹中的 CSV 文件（设置 > 打开日志文件夹）。每次连接新建一个文件 hub-data-<日期>-<时间>.csv。
  可用 Excel 打开；若仍在记录，请先复制文件。可用它观察集线器自动模式在一晚上的行为。
  加热带列：Dew1/Dew2Mode（0=自动，1=手动，2=开/关）、Dew1/Dew2Enabled（1=加热带已开启）、Dew1/Dew2OutputPct（各模式下的实际加热功率百分比）。
  2.8.2 版重命名了这些列；2.8.0/2.8.1 生成的文件使用旧列名 Dew*Flag、Dew*AutoValue（即 Enabled）和 Dew*ManualPct（即 OutputPct）。

关于英文版
  本中文版是独立的驱动（ProgID 为 ASCOM.GeminiHubAdv3CN.*），与英文版互不影响。
  只需安装其中一个：说中文的用户安装中文版即可。

更新
  关闭 NINA，运行新的安装程序。它会就地替换旧版本并保留您的设置。

卸载
  Windows 设置 > 应用 >“Gemini 集线器 Advanced 3 ASCOM 驱动（中文版）”> 卸载。
  （如需彻底重置，请同时删除 %LOCALAPPDATA%\GeminiHubAscomCN。）

故障排除
  * COM 端口列表中没有集线器：检查 USB 线，并在 Windows 设备管理器中查看。
  * 连接时提示“拒绝访问”：其他程序（厂商工具、另一个 NINA）占用了该端口。
  * 反馈问题时，请附上 %LOCALAPPDATA%\GeminiHubAscomCN\logs 中最新的日志文件。

安装程序的中文界面文字使用社区翻译（Inno Setup Chinese Simplified Translation，作者 Kira / Zhenghan Yang）。

许可证（MIT）
  以下英文原文为准；同样的文本也保存在安装文件夹的 LICENSE.txt 中。

  MIT License

  Copyright (c) 2026 Gerald R. Miller

  Permission is hereby granted, free of charge, to any person obtaining a copy
  of this software and associated documentation files (the "Software"), to deal
  in the Software without restriction, including without limitation the rights
  to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
  copies of the Software, and to permit persons to whom the Software is
  furnished to do so, subject to the following conditions:

  The above copyright notice and this permission notice shall be included in all
  copies or substantial portions of the Software.

  THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
  IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
  FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
  AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
  LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
  OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
  SOFTWARE.
