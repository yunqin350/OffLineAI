# OffLineAI Logo 资产说明

## 矢量图版本（可直接在浏览器 / 矢量软件中打开，也可作为 `<img>` 引用）

| 文件 | 说明 | 建议用途 |
| --- | --- | --- |
| `offlineai-mark.svg` | 方形图标（圆角深色底 + 白色环形符号），viewBox 1243×1243 | 应用图标、头像、水印 |
| `offlineai-wordmark.svg` | `OffLineAI` 字标，viewBox 1911×309，`fill=currentColor` | 横排品牌名、深色/浅色背景 |
| `offlineai-logo.svg` | 图标 + 字标横版组合，viewBox 453×72 | README 头图、关于页、宣传物料 |
| `logo-animation.html` | 代码版 Logo 动画（自包含 HTML/CSS/JS，无依赖） | 备用代码 / 独立演示 |

矢量文件由原 Logo 位图二值化后经 vtracer 轮廓追踪生成，路径为纯矢量，可任意缩放。

## 动画说明

- 播放顺序：圆环旋转一整圈（760ms，缓入缓出）→ 620ms 时左侧字标从左向右揭示（560ms，clip-path + 轻微位移动画），总时长约 1.18s。
- 网页端：`webui/index.html` 左上角品牌按钮已内联同一套 SVG；点击时播放一次。
- 桌面端：`src/Program.cs` 的启动进度窗用 GDI+ 代码绘制同一段动画（不依赖动画图片或视频），加载时自动播放一次。
- 交互与实现参考 GitHub 开源思路：
  - [liderbektas/logo-draw-animation](https://github.com/liderbektas/logo-draw-animation)：SVG 描边/路径动画，使用 `stroke-dashoffset` 与统一时长，无运行时依赖。
  - [AleBrito124356/svg-animation-lab](https://github.com/AleBrito124356/svg-animation-lab)：`transform-box: fill-box`、`pathLength` 归一化与 CSS transform 围绕自身中心旋转的技巧。
- 本项目动画为纯 CSS keyframes + 原生 JS class 切换，不引入外部库。
