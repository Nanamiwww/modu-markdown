// Only include syntax that is supported by the built-in renderer.
// Keep delimiters in every example so that a single copy can be pasted into the source pane.
const referenceGroups = [
  {
    name: "数学公式", guide: "科研排版", formula: true,
    entries: [
      {
        title: "分数与求和",
        text: "用双美元符号单独排一行。分子、分母分别写进花括号，下标和上标给出求和范围。",
        source: String.raw`$$x_{\mathrm{mean}}=\frac{1}{n}\sum_{i=1}^{n}x_i$$`,
        keywords: "均值 平均值 块级公式 Σ 求和符号"
      },
      {
        title: "行内公式与上下标",
        text: "单美元符号让公式跟着正文走。下标用 _，上标用 ^，多字符参数用花括号括起。",
        source: String.raw`$x_i^2 + y_i^2 = r^2$`,
        keywords: "平方 指数"
      },
      {
        title: "根式与希腊字母",
        text: "根号后的方括号填写根指数。省去方括号时表示平方根。",
        source: String.raw`$$\frac{x_i^2+\sqrt[3]{y}}{\sqrt{2}}=\alpha$$`,
        keywords: "立方根 α"
      },
      {
        title: "定积分",
        text: "积分号后的下标写下限，上标写上限。用反斜杠加逗号留出窄空格。",
        source: String.raw`$$\int_0^1 x^2\,\mathrm{d}x=\frac{1}{3}$$`,
        keywords: "微积分 ∫"
      },
      {
        title: "矩阵与列对齐",
        text: "用 & 分列，双反斜杠换行。bmatrix 使用方括号，pmatrix 使用圆括号。",
        source: String.raw`$$\begin{bmatrix}a & b \\ c & d\end{bmatrix}$$`,
        keywords: "matrix array"
      },
      {
        title: "分段函数",
        text: "cases 自动添加左花括号，每一行依次写函数值和对应条件。",
        source: String.raw`$$
F(t)=\begin{cases}
0, & t<0 \\
1-e^{-\lambda t}, & t\ge 0
\end{cases}
$$`
      },
      {
        title: "多行公式与编号",
        text: "在等号前放 & 对齐各行。编号需用 tag 显式指定，align 不会自动编号。",
        source: String.raw`$$
\begin{align}
A &= \varepsilon c l \tag{1}\\
T &= 10^{-A} \tag{2}
\end{align}
$$`,
        keywords: "aligned"
      },
      {
        title: "公式标签与交叉引用",
        text: "用 label 指定唯一的键。正文里的 eqref 会带上圆括号，单击编号可以跳转。",
        source: String.raw`$$E=mc^2\tag{3}\label{eq:mass}$$

见式 $\eqref{eq:mass}$。`,
        keywords: "ref 编号"
      },
      {
        title: "定义常用命令",
        text: "先定义宏，再用花括号传入参数。后面的公式也可以使用同一个命令。",
        source: String.raw`$$\newcommand{\conc}[1]{\left[\mathrm{#1}\right]}\conc{A}_t=\conc{A}_0\,e^{-kt}$$`,
        keywords: "自定义命令"
      },
      {
        title: "公式目录与诊断",
        text: "打开「科研 → 公式目录与诊断」，搜索 #(1) 精确定位编号。勾选「只看问题」检查命令、重复标签和缺失引用。未配对的分隔符可能使公式无法进入目录。",
        keywords: "显示原文 报错 错误 排错 TeX TikZ chemfig"
      }
    ]
  },
  {
    name: "化学式", guide: "科研排版", formula: true, keywords: "mhchem",
    entries: [
      {
        title: "水的自偶电离",
        text: "用 ce 排版元素、下标和电荷。<=> 表示可逆反应，单向箭头写作 ->。",
        source: String.raw`$$\ce{2H2O <=> H3O+ + OH-}$$`,
        keywords: "平衡 化学方程式 反应式 ⇌"
      },
      {
        title: "离子与电荷",
        text: "铁离子写 Fe^3+，上标表示 +3 价。Fe3+ 中的数字会排成下标。",
        source: String.raw`$\ce{Fe^3+}$、$\ce{SO4^2-}$、$\ce{NH4+}$`,
        keywords: "Fe³⁺ SO₄²⁻ 铵根 硫酸根"
      },
      {
        title: "结晶水与配合物",
        text: "星号连接结晶水。方括号外用 ^ 写整个配离子的电荷。",
        source: String.raw`$\ce{CuSO4*5H2O}$、$\ce{[Cu(NH3)4]^2+}$`,
        keywords: "五水硫酸铜 水合物"
      },
      {
        title: "在反应箭头上写条件",
        text: "箭头后的第一对方括号写上方条件，第二对写下方条件。可插入中文和常用符号。",
        source: String.raw`$$\ce{N2 + 3H2 <=>[催化剂][高温、高压] 2NH3}$$`,
        keywords: "合成氨"
      },
      {
        title: "气体与沉淀",
        text: "在生成物后留空格，再写 ^ 或 v 表示气体逸出或沉淀。",
        source: String.raw`$$\ce{CaCO3 ->[\Delta] CaO + CO2 ^}\qquad \ce{Ag+ + Cl- -> AgCl v}$$`,
        keywords: "上箭头 下箭头"
      },
      {
        title: "核素与自由基",
        text: "质量数和原子序数分别写在元素左上、左下。点号和电荷写在右上角的同一组花括号里。",
        source: String.raw`$\ce{^{14}_{6}C}$、$\ce{O2^{.-}}$`,
        keywords: "同位素 超氧"
      },
      {
        title: "单键、双键与三键",
        text: "用连字符、等号或井号连接原子。复杂结构图需要专用绘图工具。",
        source: String.raw`$\ce{CH3-CH2-OH}$、$\ce{CH2=CH2}$、$\ce{HC#CH}$`,
        keywords: "化学键 结构式"
      }
    ]
  },
  {
    name: "数值与单位", guide: "公式与Office", formula: true, keywords: "siunitx",
    entries: [
      {
        title: "温度与不确定度",
        text: "把数值和单位分开写。用 +- 输入 ±，也可以用 qty 代替 SI。",
        source: String.raw`$\SI{25}{\celsius}$、$\SI{2.5+-0.1}{\celsius}$`,
        keywords: "摄氏度 °C 误差"
      },
      {
        title: "科学计数法",
        text: "用 e 引出指数。带不确定度时，指数作用于包括误差在内的整组数字。",
        source: String.raw`$\num{6.02214076e23}$、$\num{1.23+-0.04e5}$`,
        guide: "使用说明"
      },
      {
        title: "复合单位与分母",
        text: "per 只作用于紧随其后的一个单位。分母含多项时，每项各写一个 per。",
        source: String.raw`$\si[per-mode=symbol]{\joule\per\mole\per\kelvin}$`,
        keywords: "分式 斜杠 J/(mol K)"
      },
      {
        title: "浓度",
        text: "用 pu 将数值与简写单位放在同一对花括号中，单位后的负数表示负指数。",
        source: String.raw`$\pu{1.2e-3 mol L-1}$`,
        keywords: "摩尔浓度 物质的量",
        guide: "使用说明"
      },
      {
        title: "波长、光子能量与剂量率",
        text: "常用缩写区分大小写。以每分钟为单位时可用 per-mode=symbol 显示斜杠。",
        source: String.raw`$\qty{365}{\nm}$、$\qty{25}{\keV}$、$\qty[per-mode=symbol]{1.5}{\mGy\per\minute}$`,
        keywords: "X 射线 纳米 光谱"
      },
      {
        title: "温度范围与角度",
        text: "范围的起点和终点分别传入。角度的度、分、秒用分号分开。",
        source: String.raw`$\qtyrange{10}{20}{\celsius}$、$\ang{12;30;15}$`,
        guide: "使用说明"
      },
      {
        title: "百分号与注释",
        text: "普通公式中直接输入 % 会开始行注释。要显示百分号可用反斜杠转义，在 SI 的单位参数中可直接写 %。",
        source: String.raw`$35\%$、$\SI{35}{%}$`,
        guide: "科研排版"
      }
    ]
  },
  {
    name: "Markdown 与图表", guide: "使用说明",
    entries: [
      {
        title: "正文里的上下标",
        text: "直接在字母后写波浪号或脱字符。两个数字之间的波浪号会保留，方便写范围。",
        source: "H~2~O、Fe^3+^、SO~4~^2-^",
        keywords: "化学式 上标 下标"
      },
      {
        title: "标题与目录",
        text: "将 [TOC] 单独放一段，墨读会根据文稿里的标题生成目录。",
        source: "# 实验笔记\n\n[TOC]\n\n## 对照实验\n\n## 记录与复核"
      },
      {
        title: "任务清单",
        text: "单击预览里的复选框可以切换完成状态，对应的源码会一起更新。",
        source: "- [x] 复核样品编号\n- [ ] 检查平均值",
        keywords: "待办 todo"
      },
      {
        title: "表格与对齐",
        text: "分隔行右端的冒号表示右对齐，两端都有冒号表示居中。",
        source: "| 样品 | 批次 | 读数 |\n| --- | :---: | ---: |\n| A01 | I | 420 |\n| B01 | I | 318 |",
        keywords: "table"
      },
      {
        title: "脚注",
        text: "正文与文末使用相同的键，单击预览中的编号跳转到说明。",
        source: "下表使用模拟数据。[^data]\n\n[^data]: 仅用于演示筛选。"
      },
      {
        title: "双向链接",
        text: "按 Ctrl+Alt+O 把 samples 设为资料库。用井号指定章节，竖线之后写显示名称，在目标文档里查看反向引用。",
        source: "[[练习记录#阅读提示|练习记录]]",
        guide: "本地资料库",
        keywords: "反链 wiki"
      },
      {
        title: "离线流程图",
        text: "在 mermaid 代码围栏里用 LR 从左向右排列。TD 从上向下排列。遇到不支持的结构会保留原始代码。",
        source: "~~~mermaid\nflowchart LR\nA[读取样本] --> B[筛选复测]\nB --> C[核对均值]\n~~~",
        guide: "离线图表"
      },
      {
        title: "时序图",
        text: "用 participant 声明参与者，在箭头后填写每一步的说明。",
        source: "~~~mermaid\nsequenceDiagram\nparticipant A as 采集端\nparticipant B as 记录库\nA->>B: 保存读数\nB-->>A: 返回编号\n~~~",
        guide: "离线图表"
      },
      {
        title: "甘特图",
        text: "每项任务指定起始日期或前置任务，d 表示天数。日期按自然日计算。",
        source: "~~~mermaid\ngantt\ndateFormat YYYY-MM-DD\nsection 实验\n准备 :a, 2026-01-01, 3d\n采集 :b, after a, 4d\n~~~",
        guide: "离线图表"
      }
    ]
  },
  {
    name: "文献与审阅", guide: "科研排版",
    entries: [
      {
        title: "插入 BibTeX 引用",
        text: "在「科研」中载入 samples 里的「示例文献.bib」，再粘贴这个虚构示例。每对方括号写一个键，键区分大小写。",
        source: "示例测量方法见 [@demo]。",
        keywords: "文献 引用键 cite"
      },
      {
        title: "使用 Zotero 导出的文献库",
        text: "从 Zotero 导出本地 BibTeX 或 BibLaTeX 文件，在「科研」里载入。更新文件后选「刷新全部文献库」。墨读只读取本地导出文件，不连接 Zotero。",
        keywords: ".bib 保存关联"
      },
      {
        title: "选择参考文献格式",
        text: "「科研 → 参考文献格式」提供简明、GB/T 7714、ACS 和 APA。前三种按首次出现顺序编号，APA 采用作者与年份。预设为近似格式，投稿前请人工核对。",
        keywords: "国标 文献样式"
      },
      {
        title: "核对缺失或重复的引用",
        text: "选择「科研 → 引用诊断」，检查缺失的键、同键冲突和同 DOI 异键。需要优先使用的文献库先载入，再追加其他库。",
        keywords: "冲突 参考文献"
      },
      {
        title: "五色高亮与批注汇总",
        text: "选中文字后按 Ctrl+Alt+M 添加高亮、下划线或批注。按 Ctrl+Shift+M 按颜色和关键词筛选，选「导出」可汇总本窗口多篇文稿的标记。",
        guide: "审阅与批注",
        keywords: "导出批注"
      },
      {
        title: "对比外部修改",
        text: "按 F7 或 Shift+F7 逐处查看变更，Ctrl+Shift+F7 打开并排对比。编辑区和磁盘版本都改动时，可先另存一份副本。",
        guide: "审阅与批注",
        keywords: "差异 比较 冲突 自动刷新"
      }
    ]
  },
  {
    name: "Office 与分享", guide: "图表与分享",
    entries: [
      {
        title: "导出 Word 或 PowerPoint 公式",
        text: "右击已排版公式，选择「放大与导出」，保存为单公式 DOCX 或单页 PPTX。支持的结构能在 Office 中继续编辑。请使用新文件名。",
        guide: "公式与Office",
        keywords: "OMML 可编辑公式"
      },
      {
        title: "复制公式或保存图片",
        text: "在预览里右击公式，可复制 LaTeX 源码、MathML 或高清 PNG。保存为 SVG 可保留矢量轮廓。复杂结构无法转换为可编辑公式时，试用图片。",
        guide: "公式与Office",
        keywords: "透明 图像"
      },
      {
        title: "导出 Excel 工作簿",
        text: "按 Ctrl+Alt+I 进入图表索引，选中表格并展开查看。按 Ctrl+F 输入筛选词，检查命中行数，再复制到 Excel 或导出 XLSX、CSV。",
        keywords: "宽表 数据"
      },
      {
        title: "导出 PDF 与隐私模式",
        text: "按 Ctrl+Shift+P 检查页面。隐私模式省去页眉、页脚、标题书签和目录外图片。正文、文献及目录内图片仍会保留，分享前请逐页核对。",
        keywords: "打印 分页"
      },
      {
        title: "离线网页与附件",
        text: "按 Ctrl+Shift+E 导出 HTML。要一起发图片和附件，选「阅读 → 打包离线网页与附件」。手动选择的其他附件会原样复制，分享前请检查。",
        guide: "使用说明",
        keywords: "ZIP 打包"
      },
      {
        title: "批量导出与合并",
        text: "先保存各文稿，再按 F10 打开「批量导出与合并」，添加本地文件并排序。可逐篇生成 PDF 或 HTML，也可合并 Markdown。批量处理不套用当前标签页的文献库和批注。",
        guide: "批量导出与合并"
      }
    ]
  },
  {
    name: "阅读与快捷键", guide: "使用说明",
    entries: [
      {
        title: "切换视图与可视编辑",
        text: "Ctrl+1 看源码，Ctrl+2 分栏，Ctrl+3 预览。按 Ctrl+4 打开可视编辑，Ctrl+Enter 应用到文稿，Ctrl+S 保存。",
        guide: "可视编辑与长文"
      },
      {
        title: "并排阅读两份文稿",
        text: "Ctrl+Alt+D 打开只读快照。F6 在两侧切换，F5 刷新两侧内容。同步滚动按比例计算，章节可以分别定位。",
        guide: "并排阅读",
        keywords: "多文档 对照"
      },
      {
        title: "补全命令与引用",
        text: "源码区按 Ctrl+J 打开建议。输入 /ta 找表格和任务，输入反斜杠查公式命令。载入文献库后输入 [@ 匹配引用键。按 Tab 或 Enter 插入。",
        guide: "源码编辑",
        keywords: "自动补全 模板"
      },
      {
        title: "查找正文与公式",
        text: "在预览中按 Ctrl+F，输入 H2O 也能找到 H₂O 和常见公式写法。F3 跳到下一处，Shift+F3 返回。需要区分 Co 与 CO 时开启「区分大小写」。",
        guide: "科研排版",
        keywords: "搜索"
      },
      {
        title: "资料库与跨文件搜索",
        text: "按 Ctrl+Alt+O 选择文件夹，Ctrl+Shift+F 搜索磁盘上的文稿。「检索与关系图」可组合筛选标签、属性和失效链接。",
        guide: "本地资料库",
        keywords: "双向链接 反链 图谱"
      },
      {
        title: "切换标签页与沉浸阅读",
        text: "Ctrl+T 新建标签，Ctrl+Tab 切换，Ctrl+Shift+O 收起侧栏。F11 进入沉浸阅读，Esc 返回。",
        keywords: "全屏"
      },
      {
        title: "主题与快捷键设置",
        text: "Ctrl+Shift+L 切换主题。按 F10 打开「个性化与快捷键」，可调整主色、字体、行距及部分主窗口快捷键。这里列出的是默认按键。",
        guide: "个性化",
        keywords: "字号 深色 浅色"
      }
    ]
  },
  {
    name: "备份与更新", guide: "版本历史",
    entries: [
      {
        title: "自动备份与历史恢复",
        text: "Ctrl+Alt+V 打开版本历史，比较后选择「恢复左栏版本」。恢复先进入编辑区，Ctrl+S 才写回原文件。需要保留两份时请选择「另存副本」。",
        keywords: "找回 回退 还原 恢复草稿"
      },
      {
        title: "快照和保留上限",
        text: "普通会话默认开启自动备份。可用 Ctrl+Alt+V 创建带备注的快照。每个路径最多保留 30 版，累计正文不超过 128 MiB。图片、附件和批注请另行备份。"
      },
      {
        title: "数据目录与便携模式",
        text: String.raw`默认目录为 %LOCALAPPDATA%\CodexMarkdownReader。启动前在程序旁放置空文件 portable.flag，可将数据存到同目录下的 data。原有数据不会自动迁移，历史正文和批注未加密。`,
        guide: "使用说明",
        keywords: "草稿 设置"
      },
      {
        title: "检查更新与回退",
        text: "按 F10 选择「检查更新与自动升级」。自动升级默认关闭。升级前备份笔记及数据目录，保留旧程序。回退程序不会还原已保存的正文。",
        guide: "更新与回退"
      }
    ]
  }
];
