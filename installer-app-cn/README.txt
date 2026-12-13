Gemini Hub Control（简体中文版）
================================

适用于 Gemini AstroPower & Data Hubs Advanced 3 的 Windows 程序。它以普通窗口显示与 ASCOM 驱动实时状态窗口相同的仪表盘，
不需要 NINA，也不需要 ASCOM。

显示与功能
  * 输入电压、12V 负载（A / W）、露点余量和镜头温度仪表
  * USB A-F 和 DC1-DC5 输出状态（双击输出可开关；DC 输出会先确认；DC1 始终开启）
  * 两路防露加热带：双击“自动 / 手动”标签切换；手动模式下拖动功率条设置功率；右键点击标签可选 自动 / 手动 / 关闭
  * 来自集线器 AHT20 传感器的气温、湿度和露点
  * 右上角的 °C / °F 切换和“保持在最前”图钉

选择 COM 端口和设置
  点击窗口顶部的菜单按钮（三条横线）：
    设置...        COM 端口、“查找集线器”、°C / °F、防露加热带模式和传感器缺失回退、日志文件夹
    COM 端口       本机 COM 端口的快速列表（打勾的是正在使用的端口）
    连接 / 断开连接
    退出
  首次启动且尚未选择 COM 端口时，设置窗口会自动打开。
  集线器被拔出时，程序会不断重试，插回后自动重新连接。

重命名输出口
  右键点击 USB / DC 输出口或加热带名称 > 重命名...（最多 14 个字符），或在 设置 >“开关名称”中输入。
  右键点击输出口 > 锁定：窗口将忽略对它的双击（圆点变为挂锁图标）。
  锁定仅影响窗口，不影响 ASCOM / NINA 的开关操作。
  留空则使用默认名称。名称过长时按钮上以“...”缩短，鼠标悬停可查看全名。
  名称与 ASCOM 驱动共用（同一设置文件夹），NINA 连接时读取这些名称。

将防露端口用作普通开关
  右键点击 DEW 标签 > 开关（普通开/关）。标签显示“开关”，功率条被开/关按钮取代；双击该按钮切换端口（会先确认）。
  选择 自动 或 手动 可恢复为加热带使用（双击标签也会回到自动）。以开关模式进入的端口初始为关闭。
  右键点击 DEW 名称 > 锁定，可禁止在本窗口中更改该端口。传感器丢失回退不影响开关端口。

隐藏到托盘
  默认情况下，X 会退出程序并释放 COM 端口。若希望其继续在通知区域图标中运行，请在 设置 中勾选
  “关闭窗口后应用继续在托盘运行”（双击图标，或右键 > 显示状态窗口 / 退出）。在托盘运行时仍占用 COM 端口，退出后才会释放。

数据记录（CSV）
  设置 >“数据记录（CSV）：每 N 秒记录一行”（默认关闭）会将环境温度、湿度、露点、镜头温度、镜头与露点之差、镜头与环境之差、
  两路加热带数值以及电压/电流/功率写入日志文件夹中的 CSV 文件（设置 > 打开日志文件夹）。每次连接新建一个文件 hub-data-<日期>-<时间>.csv。
  可用 Excel 打开；若仍在记录，请先复制文件。可用它观察集线器自动模式在一晚上的行为。

设置和日志
  %LOCALAPPDATA%\GeminiHubAscomCN（与 ASCOM 驱动中文版相同的位置，因此 COM 端口、单位和加热带设置是共享的，只需配置一次）。

重要：同一时间只有一个程序可以使用集线器的 COM 端口。使用本程序前请关闭 NINA（或断开其中的 Gemini 开关设备），反之亦然。

系统要求：Windows 10 或 11，以及 .NET Framework 4.8（新版 Windows 已自带）。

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
