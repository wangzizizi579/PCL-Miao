#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
PCL Miao 发布后台 —— 远程自动部署（Paramiko，兼容 Python 3.8）

步骤
  1. 建目录、建系统用户 pclpanel
  2. 上传 panel.py / admin.html 到 /opt/pcl-panel
  3. 写 /opt/pcl-panel/panel.env 与 systemd 单元，启动
  4. 自检 /healthz 与 /config.json
  5. 探测已有 nginx / openresty 站点，生成反代片段
     加 --inject 某个站点 conf 可自动写入并 nginx -t 校验（失败自动回滚）

用法
  python deploy_remote.py --host 你的服务器IP --user root --password SSH密码
  python deploy_remote.py --host 你的服务器IP --user root --password SSH密码 --public
  python deploy_remote.py --host 你的服务器IP --user root --password SSH密码 --inject /www/server/panel/vhost/nginx/站点.conf
"""

import argparse
import os
import secrets
import string
import sys

try:
    import paramiko
except ImportError:
    sys.stderr.write("缺少 paramiko： python -m pip install paramiko\n")
    raise SystemExit(2)

APP_DIR = "/opt/pcl-panel"
DATA_DIR = "/opt/pcl-panel/data"
UNIT_PATH = "/etc/systemd/system/pcl-panel.service"
ENV_PATH = "/opt/pcl-panel/panel.env"

UNIT = """[Unit]
Description=PCL Miao 发布后台
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
User=pclpanel
Group=pclpanel
EnvironmentFile={env}
Environment=PCL_PANEL_DATA={data}
Environment=PYTHONUNBUFFERED=1
ExecStart=/usr/bin/python3 {app}/panel.py --data-dir {data} --port {port} --bind {bind}
Restart=always
RestartSec=3
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=full
ReadWritePaths={data}

[Install]
WantedBy=multi-user.target
"""

FRAGMENT = """    # PCL Miao 发布后台（由 deploy_remote.py 生成）
    location /pclpanel/ {{
        proxy_pass http://127.0.0.1:{port}/;
        proxy_http_version 1.1;
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_request_buffering off;
        proxy_buffering off;
        client_max_body_size 512m;
        proxy_read_timeout 600s;
    }}
"""

NGINX_TEST = ("(command -v nginx >/dev/null 2>&1 && nginx -t) || "
              "([ -x /www/server/nginx/sbin/nginx ] && /www/server/nginx/sbin/nginx -t) || "
              "([ -x /usr/local/openresty/nginx/sbin/nginx ] && "
              "/usr/local/openresty/nginx/sbin/nginx -t)")

NGINX_RELOAD = ("(command -v nginx >/dev/null 2>&1 && nginx -s reload) || "
                "([ -x /www/server/nginx/sbin/nginx ] && /www/server/nginx/sbin/nginx -s reload) || "
                "([ -x /usr/local/openresty/nginx/sbin/nginx ] && "
                "/usr/local/openresty/nginx/sbin/nginx -s reload) || systemctl reload nginx")


def rand_password(n=18):
    alphabet = string.ascii_letters + string.digits
    return "".join(secrets.choice(alphabet) for _ in range(n))


class Remote:
    def __init__(self, host, port, user, password, key_path, timeout=20):
        self.client = paramiko.SSHClient()
        self.client.set_missing_host_key_policy(paramiko.AutoAddPolicy())
        kwargs = {
            "hostname": host,
            "port": port,
            "username": user,
            "timeout": timeout,
            "banner_timeout": timeout,
            "auth_timeout": timeout,
            "allow_agent": False,
            "look_for_keys": False,
        }
        if password:
            kwargs["password"] = password
        if key_path:
            kwargs["key_filename"] = key_path
        self.client.connect(**kwargs)
        self.sftp = self.client.open_sftp()

    def run(self, cmd, quiet=False):
        _, stdout, stderr = self.client.exec_command(cmd, timeout=180)
        out = stdout.read().decode("utf-8", "replace")
        err = stderr.read().decode("utf-8", "replace")
        code = stdout.channel.recv_exit_status()
        if not quiet:
            for line in (out + err).strip().splitlines():
                print("   " + line)
        return code, out, err

    def put(self, local, remote):
        self.sftp.put(local, remote)
        return self.sftp.stat(remote).st_size

    def write(self, remote, text):
        with self.sftp.file(remote, "w") as fp:
            fp.write(text)

    def read(self, remote):
        with self.sftp.file(remote, "r") as fp:
            return fp.read().decode("utf-8", "replace")

    def close(self):
        try:
            self.sftp.close()
        finally:
            self.client.close()


def detect_sites(rem):
    code, out, _ = rem.run(
        "for d in /www/server/panel/vhost/nginx /www/server/nginx/conf/vhost "
        "/etc/nginx/conf.d /usr/local/openresty/nginx/conf/conf.d /etc/nginx/sites-enabled; do "
        "if [ -d \"$d\" ]; then echo \"DIR $d\"; ls -1 \"$d\" 2>/dev/null | sed \"s|^|FILE |\"; fi; done",
        quiet=True)
    dirs, files = [], []
    for line in out.splitlines():
        if line.startswith("DIR "):
            dirs.append(line[4:].strip())
        elif line.startswith("FILE "):
            files.append(line[5:].strip())
    return dirs, files


def main(argv=None):
    ap = argparse.ArgumentParser(description="PCL Miao 发布后台远程部署")
    ap.add_argument("--host", required=True)
    ap.add_argument("--ssh-port", type=int, default=22)
    ap.add_argument("--user", default="root")
    ap.add_argument("--password", default="")
    ap.add_argument("--key", default="")
    ap.add_argument("--port", type=int, default=8765, help="面板监听端口")
    ap.add_argument("--bind", default="127.0.0.1", help="127.0.0.1 走反代；0.0.0.0 直接对外")
    ap.add_argument("--public", action="store_true", help="等价于 --bind 0.0.0.0")
    ap.add_argument("--panel-password", default="", help="后台密码，留空自动生成")
    ap.add_argument("--inject", default="", help="自动把反代片段写入该站点 conf 并 nginx -t")
    args = ap.parse_args(argv)

    if args.public:
        args.bind = "0.0.0.0"
    panel_password = args.panel_password or rand_password()
    here = os.path.dirname(os.path.abspath(__file__))
    local_panel = os.path.join(here, "panel.py")
    local_admin = os.path.join(here, "admin.html")
    for path in (local_panel, local_admin):
        if not os.path.isfile(path):
            sys.stderr.write("缺少文件：%s\n" % path)
            return 2

    print("[1/6] 连接 %s@%s:%d" % (args.user, args.host, args.ssh_port))
    rem = Remote(args.host, args.ssh_port, args.user, args.password, args.key)
    try:
        print("[2/6] 目录与系统用户")
        rem.run("mkdir -p %s/files" % DATA_DIR)
        rem.run("id -u pclpanel >/dev/null 2>&1 || "
                "useradd --system --no-create-home --shell /usr/sbin/nologin pclpanel")
        rem.run("command -v python3 >/dev/null 2>&1 || (apt-get update -y && apt-get install -y python3)")

        print("[3/6] 上传程序")
        for local in (local_panel, local_admin):
            size = rem.put(local, APP_DIR + "/" + os.path.basename(local))
            print("   %s（%d 字节）" % (os.path.basename(local), size))

        print("[4/6] systemd 单元与 env")
        rem.write(ENV_PATH, "PCL_PANEL_PASSWORD=%s\n" % panel_password)
        rem.run("chmod 600 %s" % ENV_PATH)
        rem.write(UNIT_PATH, UNIT.format(env=ENV_PATH, data=DATA_DIR, app=APP_DIR,
                                         port=args.port, bind=args.bind))
        rem.run("chown -R pclpanel:pclpanel %s && chmod 755 %s" % (DATA_DIR, APP_DIR))
        rem.run("systemctl daemon-reload")
        rem.run("systemctl enable pcl-panel 2>/dev/null | tail -2")
        rem.run("systemctl restart pcl-panel")

        print("[5/6] 自检")
        rem.run("sleep 1")
        code, out, _ = rem.run("curl -sS -m 5 http://127.0.0.1:%d/healthz" % args.port, quiet=True)
        if out.strip() != "ok":
            print("   healthz 未通过，最近日志：")
            rem.run("journalctl -u pcl-panel -n 30 --no-pager")
            return 1
        print("   /healthz = ok")
        code, out, _ = rem.run("curl -sS -m 5 http://127.0.0.1:%d/config.json" % args.port, quiet=True)
        print("   /config.json = " + " ".join(out.split()))

        print("[6/6] 反代")
        dirs, files = detect_sites(rem)
        if dirs:
            print("   站点目录：" + ", ".join(dirs))
            if files:
                print("   站点配置：" + ", ".join(files[:12]))
        else:
            print("   未发现 nginx 站点目录")
        fragment = FRAGMENT.format(port=args.port)
        rem.write(APP_DIR + "/nginx-pcl-panel.conf", fragment)
        print("   反代片段：%s/nginx-pcl-panel.conf" % APP_DIR)

        if args.inject:
            print("   注入 %s" % args.inject)
            bak = args.inject + ".bak-pclpanel"
            rem.run("cp -f %s %s" % (args.inject, bak))
            current = rem.read(args.inject)
            if "location /pclpanel/" in current:
                print("   已存在 location /pclpanel/，跳过")
            else:
                idx = current.rfind("}")
                rem.write(args.inject, current[:idx] + "\n" + fragment + current[idx:])
                code, out, err = rem.run(NGINX_TEST, quiet=True)
                if code != 0:
                    print("   nginx -t 失败，已回滚")
                    print("   " + (out + err).strip()[:600])
                    rem.run("cp -f %s %s" % (bak, args.inject))
                else:
                    print("   nginx -t 通过，重载")
                    rem.run(NGINX_RELOAD)
    finally:
        rem.close()

    host_part = "127.0.0.1" if args.bind == "127.0.0.1" else args.host
    print("")
    print("部署完成")
    print("  后台：   http://%s:%d/admin" % (host_part, args.port))
    print("  用户名： admin")
    print("  密码：   %s" % panel_password)
    print("  配置：   http://%s:%d/config.json" % (host_part, args.port))
    if args.bind == "127.0.0.1":
        print("  提示：当前只监听本机，需在站点挂 /pclpanel/ 反代，或改 --public 直接对外")
    return 0


if __name__ == "__main__":
    sys.exit(main())
