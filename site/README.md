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

更新站点、正式版标签 CI 成功、发布正式 GitHub Release 或手动运行 Pages 时，GitHub Actions 从 `main` 检出站点。
`tools/sync-site.ps1` 按数字选择最高的 `v主版本.次版本.修订号` 稳定标签，并等候该版本的所有 NuGet 包完成索引。

- 早于 `0.3.0` 的版本检查历史五包，包含独立的 `Lolitacoding.Nacos.Extensions.DependencyInjection`。
- `0.3.0` 检查四包。主包提供 DI、显式启动预连接和 Worker 可用的健康检查。Configuration、ServiceDiscovery 和 AspNetCore 三个适配包各自依赖主包。
- 高于 `0.3.0` 的版本增加 `Lolitacoding.Nacos.Extensions.AI`，检查五包。AI 适配包提供 Prompt 消息、中间件和远程 MCP 会话。
- 索引缺项或网络故障会触发重试。超过重试次数后流程终止，保留上次部署。索引完成后可以重跑 Pages。

仓库中的 `0.2.0` 是离线预览版本，也是部署的最低版本。`index.html` 的 `before-0.3` 区块供旧版本使用，`since-0.3` 注释中的内容会在 `0.3.0` 起显示，`after-0.3` 注释中的 AI 包行在更高版本就绪后显示。脚本在部署副本中一起切换包表、示例、安装命令、对应标签的文档链接、静态资源版本和站点地图。运行以下命令可使用固定标签和模拟响应离线验证切换与失败保留行为。

```powershell
pwsh -NoProfile -File ./tools/test-sync-site.ps1
```

站点是项目页，地址带仓库名。页面里的 `canonical`、Open Graph、`sitemap.xml`、`robots.txt`
和 404 的资源路径都已按 `/nacos-dotnet/` 写好；仓库再改名或绑定自定义域名时，这几处要一起改。

## 改内容时注意

- 页面上的版本对照表来自 `docs/faq.md` 与 `docs/releasing.md`，Nacos 支持范围变了要同步。
- 代码示例必须能编译：它们是从 README 与 `docs/quickstart.md` 抄来的，改了 API 记得一起改。
  配置 watch 的示例使用 `NacosConfigWatchEvent` 的联合类型分支。
- 修改首页版本文案时同步检查 `tools/sync-site.ps1` 的匹配规则。测试数字记录在各版本发布说明中。
- 首页默认使用亮色主题，访问者可以在页头切换深色主题；选择会保存在浏览器本地。
