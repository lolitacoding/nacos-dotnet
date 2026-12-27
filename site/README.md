# 官网

Lolitacoding 的官网，源码就在本仓库的 `site/` 下，由 GitHub Pages 从 `main` 分支发布：

<https://lolitacoding.github.io/nacos-dotnet/>

站点使用手写 HTML、CSS 与 JavaScript。本地可以直接预览，部署时由 `.github/workflows/pages.yml` 同步正式版信息。

## 结构

| 文件 | 作用 |
| --- | --- |
| `index.html` | 整站内容：定位、特性、版本对照、代码示例、包列表、快速开始、文档入口。 |
| `assets/styles.css` | 全部样式，含默认亮色主题、深色主题、响应式断点、`prefers-reduced-motion` 和打印样式。 |
| `assets/main.js` | 主题切换、代码标签页（含方向键切换）与复制按钮；禁用 JS 时所有面板仍然可见。 |
| `assets/favicon.svg` | 站点图标，也是页头的品牌标记。 |
| `assets/network.webp` | 首页的 .NET 客户端与服务节点插图。 |
| `404.html` | GitHub Pages 的自定义 404。 |
| `robots.txt` / `sitemap.xml` | 搜索引擎用。 |
| `.nojekyll` | 跳过 Jekyll；即使改回分支发布也不会被处理。 |

## 本地预览

不需要装任何东西，用任意静态服务器打开 `site/` 即可：

```bash
python -m http.server 8080 --directory site
# 然后访问 http://localhost:8080/
```

直接双击 `index.html` 也能看，只是复制按钮在 `file://` 下可能被浏览器禁用。

## 发布

Pages 的发布源为 GitHub Actions。更新站点、正式版标签 CI 成功、发布正式 GitHub Release 或手动运行 Pages 时，工作流从 `main` 检出站点。
`tools/sync-site.ps1` 选择五个 NuGet 包都已收录的最高稳定标签，按数字比较版本。发布时等候新版本完成索引，超时则保留上次部署，可在索引完成后重跑 Pages。

脚本仅改动工作流中的部署副本。仓库内的版本供离线预览，同时作为部署的最低版本。

站点是项目页，地址带仓库名。页面里的 `canonical`、Open Graph、`sitemap.xml`、`robots.txt`
和 404 的资源路径都已按 `/nacos-dotnet/` 写好；仓库再改名或绑定自定义域名时，这几处要一起改。

## 改内容时注意

- 页面上的版本对照表来自 `docs/faq.md` 与 `docs/releasing.md`，Nacos 支持范围变了要同步。
- 代码示例必须能编译：它们是从 README 与 `docs/quickstart.md` 抄来的，改了 API 记得一起改。
  配置 watch 的示例使用 `NacosConfigWatchEvent` 的联合类型分支。
- 修改首页版本文案时同步检查 `tools/sync-site.ps1` 的匹配规则。测试数字记录在各版本发布说明中。
- 首页默认使用亮色主题，访问者可以在页头切换深色主题；选择会保存在浏览器本地。
