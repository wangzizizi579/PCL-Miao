# PCL Miao 发布后台

把「启动器更新 + 公告」从手改 config.json 变成网页操作：上传安装包自动算 SHA-256 与大小，
填版本号点发布，启动器下一次请求即生效。单文件 Python，零第三方依赖，Python 3.8+ 可跑。

## 文件

| 文件 | 作用 |
| --- | --- |
| `panel.py` | 服务本体（配置、下载、后台 API） |
| `admin.html` | 后台界面 |
| `deploy_remote.py` | 从本机一键远程部署（Paramiko + SFTP），含 systemd 与反代探测 |
| `deploy.sh` | 手工在服务器上跑的等价脚本 |
| `publish.ps1` | 本机一键发布：上传 exe → 写版本槽位 → 生成 config.json |
| `nginx-pcl-panel.conf` | 反代片段参考 |

## 目标服务器现状（已探测）

- `你的服务器IP`：22 端口 OpenSSH 8.9p1（Ubuntu），支持 publickey + password
- 80 / 443 已被 **OpenResty** 占用，且把 IP 访问 301 到自身形成重定向环 —— 说明站点是按域名绑定的
- 8765 端口空闲，适合做面板监听端口

结论：不装新 nginx，把面板跑在 `127.0.0.1:8765`，再挂到现有站点的 `/pclpanel/` 下；没有域名就直接 `--public` 暴露 8765。

## 一、部署

### 方式 A：反向代理（推荐，走 80/443 和现有证书）

```powershell
cd 'C:\Users\WZC\Desktop\PCL-2.99.2.0\panel'
python deploy_remote.py --host 你的服务器IP --user root --password '你的SSH密码'
```

脚本会自动建用户、传程序、写 systemd、启动并自检，最后把反代片段写到服务器
`/opt/pcl-panel/nginx-pcl-panel.conf`。把它粘进宝塔站点 conf 的 `server { }` 里即可。

想让它自动注入并 `nginx -t` 校验（失败回滚）：

```powershell
python deploy_remote.py --host 你的服务器IP --user root --password '你的SSH密码' --inject '/www/server/panel/vhost/nginx/你的站点.conf'
```

### 方式 B：直接对外（没有域名、不想动 nginx）—— 当前采用

```powershell
python deploy_remote.py --host 你的服务器IP --user root --password '你的SSH密码' --public
```

然后在云厂商安全组放行 8765。访问 `http://你的服务器IP:8765/admin`。

**实测就是这样**：80/443 被既有 OpenResty 占着且不带域名无法挂载，
所以面板跑在 8765 直接对外，密码即 SSH 密码（由 `--panel-password` 指定）。

脚本结束时会把后台密码打印出来（没传 `--panel-password` 时随机生成 18 位）。
密码存在服务器 `/opt/pcl-panel/panel.env`（权限 600，不进 `systemctl show`）。

## 二、后台怎么用

1. **公共地址** 填面板对外的根地址，例如 `http://你的服务器IP:8765/`；
   若以后挂了域名走 80/443，改成 `https://你的域名/pclpanel/`。

   下载直链 = 公共地址 + `download/文件名`，所以这一项必须填对，填错会导致更新下载 404。
2. **公告**：Id 唯一（换 Id 等于让玩家重新看一次）、Priority 选 `important` 或 `critical` 才会弹窗，`normal` 只在列表里。
3. **更新**：选 Release / Snapshot / Debug → 选安装包上传（FileName / Url / Sha256 / Size 自动填好）
   → 补 VersionCode、VersionName、Changelog → 保存该类型。
4. **发布**：点「生成 config.json」。

启动器里「设置 → 系统 → 更新与公告服务器」填上面那个根地址。
`bin\PCL\Setup.ini` 里的预填值属于本机私有配置，不进仓库。

## 三、日常发版

```powershell
cd 'C:\Users\WZC\Desktop\PCL-2.99.2.0\panel'
$env:PCL_PANEL_URL = 'http://你的服务器IP:8765/'   # 只需设一次
.\publish.ps1 -Exe 'C:\build\PCLMiao-2.99.3.0.exe' -VersionCode 29930 -VersionName '2.99.3.0' `
   -Changelog '修了几个问题'
```

上传、算哈希、写槽位、发布四步一次做完，最后打印新的 config.json。

## 四、接口

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| GET | `/config.json` | 启动器读取的配置，`no-store` |
| GET | `/download/<文件名>` | 安装包下载，**有意不支持 `Range`**（见下文） |
| GET | `/admin` | 管理页（HTTP Basic） |
| GET | `/admin/api/state` | 当前状态 JSON |
| POST | `/admin/api/notices` | 保存公告数组 |
| POST | `/admin/api/updates` | `{"updates":{"Release":{...}}}` |
| POST | `/admin/api/settings` | `{"publicBase":"...","panelTitle":"..."}` |
| PUT | `/admin/api/upload?name=文件名` | 上传安装包，返回 Sha256 / Size / Url |
| POST | `/admin/api/publish` | 生成 config.json |
| GET | `/healthz` | 健康检查 |

## 五、为什么下载不支持断点续传

这不是漏做，是刻意的，否则在窄带宽服务器上启动器会一直下载失败。

PCL 的下载器默认开 **64 个分片**（`ModNet.vb:299` 的 `NetTaskThreadLimit = ToolDownloadThread + 1`，该设置默认 63），
每个分片只请求文件的一段。同时 `ModNet.vb:1017` 有一条判定：

```vb
' 数据包间隔大于 5s，且速度小于 1K/s，且并非单线程下载
If Th.LastReceiveTime > 0 AndAlso DeltaTime > 5000 AndAlso DeltaTime > RealDataCount AndAlso
            Th.Source.SingleThread Is Nothing Then
    Throw New TimeoutException("由于速度过慢断开链接……")
End If
```

这台服务器的公网出口实测约 **400 KB/s（3 Mbps 左右）**：单流 460 KB/s，6 并发合计 404 KB/s，
8 并发 382 KB/s —— 总带宽是硬顶，分得越细每个分片越慢。64 个分片各拿几 KB/s，
7 秒只收到几 KB，正好踩中上面那条判定，于是分片被逐个掐断、反复重试。

解法是利用 `ModNet.vb:950`：

```vb
ElseIf Th.DownloadStart > 0 AndAlso ContentLength >= FileSize Then
    Throw New RangeNotSupportedException("该下载源不支持分段下载……")
```

非首线程发 `Range: bytes=N-`，面板却回 **200 全量**（`ContentLength = 文件大小`），
PCL 便判定该源不支持分段、禁用后重试为**单线程**。而单线程因为
`Th.Source.SingleThread Is Nothing` 不成立，**完全不参与速度判定**，只按"15 秒无数据"超时，
在 400 KB/s 下非常稳。

实测对比（14.7 MB）：

| 版本 | 过程 | 结果 |
| --- | --- | --- |
| 支持 Range | 数十个分片各自超时重试 | 26 秒完成，满屏 TimeoutException |
| 忽略 Range（当前） | 2 个分片触发降级，随后单线程 | **37.9 秒，零超时零重试** |

代价是没有断点续传。对十几 MB 的启动器安装包来说，稳定比续传更重要。
如果哪天把服务器带宽升到 10 Mbps 以上，可以让 `handle_download` 重新认 `Range`
（代码里保留着完整实现，在它上面的注释块说明处改回即可）。

## 六、运维

- 数据：`/opt/pcl-panel/data/{state.json, config.json, files/}`，`state.json` 是唯一真源
- 重启：`systemctl restart pcl-panel`；日志：`journalctl -u pcl-panel -f`
- 换密码：改 `/opt/pcl-panel/panel.env` 后 `systemctl restart pcl-panel`
- 备份：`tar czf ~/pcl-panel-$(date +%F).tar.gz /opt/pcl-panel/data`
- 上 HTTPS：域名解析好后 `certbot --nginx -d 你的域名`，再把「公共地址」改成 https 重发一次

## 七、本地自测

```powershell
$env:PCL_PANEL_PASSWORD='TestPass123'
python panel.py --data-dir .\data-test --port 8799
# 浏览器 http://127.0.0.1:8799/admin ，用户名 admin
```
