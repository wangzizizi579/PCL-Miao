#!/usr/bin/env bash
# PCL Miao 发布后台上线脚本（Debian/Ubuntu，root 运行）
# 用法： bash deploy.sh '你的后台密码'
set -euo pipefail

PASSWORD="${1:-}"
if [ -z "$PASSWORD" ]; then
  echo "用法: bash deploy.sh '后台密码'"
  exit 1
fi

APP_DIR=/opt/pcl-panel
DATA_DIR=/opt/pcl-panel/data
PORT=8765

echo "==> 安装 python3"
if ! command -v python3 >/dev/null 2>&1; then
  apt-get update -y
  apt-get install -y python3
fi

echo "==> 部署文件到 $APP_DIR"
mkdir -p "$APP_DIR" "$DATA_DIR/files"
cp -f panel.py admin.html "$APP_DIR"/

echo "==> 创建系统用户"
if ! id -u pclpanel >/dev/null 2>&1; then
  useradd --system --no-create-home --shell /usr/sbin/nologin pclpanel
fi
chown -R pclpanel:pclpanel "$DATA_DIR"

echo "==> 写入 systemd 服务"
cat > /etc/systemd/system/pcl-panel.service <<EOF
[Unit]
Description=PCL Miao 发布后台
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
User=pclpanel
Group=pclpanel
Environment=PCL_PANEL_PASSWORD=$PASSWORD
Environment=PCL_PANEL_DATA=$DATA_DIR
Environment=PYTHONUNBUFFERED=1
ExecStart=/usr/bin/python3 $APP_DIR/panel.py --data-dir $DATA_DIR --port $PORT --bind 127.0.0.1
Restart=always
RestartSec=3
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=full
ReadWritePaths=$DATA_DIR

[Install]
WantedBy=multi-user.target
EOF

systemctl daemon-reload
systemctl enable pcl-panel
systemctl restart pcl-panel
sleep 1
systemctl --no-pager --lines=5 status pcl-panel || true

echo "==> 自检"
curl -sS -m 5 http://127.0.0.1:$PORT/healthz && echo
curl -sS -m 5 http://127.0.0.1:$PORT/config.json && echo

echo "完成：后台上游 127.0.0.1:$PORT，数据目录 $DATA_DIR"
