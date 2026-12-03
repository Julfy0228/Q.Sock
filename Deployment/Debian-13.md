# Запуск обычного сервера Q.Sock на Debian 13

Этот вариант использует standalone ZIP `Q.Sock-Server-linux-x64.zip` из GitHub Release. В архиве уже есть сервер, браузерный клиент и SQLite-зависимости. Moodle, Docker и установленный .NET на сервере не нужны.

Нужны домен, направленный DNS-записью на сервер, и открытые входящие порты TCP 80 и 443. Caddy выдаст HTTPS-сертификат и будет проксировать HTTP и SignalR WebSocket к Q.Sock.

## 1. Скачать и распаковать сервер

В командах ниже замени `chat.example.com` на свой домен. Для сервера ARM64 используй архив `Q.Sock-Server-linux-arm64.zip` вместо x64.

```bash
sudo apt update
sudo apt install -y ca-certificates curl unzip caddy

mkdir -p "$HOME/qsock-install"
cd "$HOME/qsock-install"
curl -fL https://github.com/Julfy0228/Q.Sock/releases/latest/download/Q.Sock-Server-linux-x64.zip -o qsock-server.zip

sudo useradd --system --home-dir /var/lib/qsock --create-home --shell /usr/sbin/nologin qsock
sudo install -d -o root -g root -m 0755 /opt/qsock
sudo unzip -o qsock-server.zip -d /opt/qsock
sudo chmod -R a+rX /opt/qsock
sudo chmod 0755 /opt/qsock/Q.Sock.Server
sudo install -d -o qsock -g qsock -m 0750 /var/lib/qsock/state /var/lib/qsock/storage
```

Если пользователь `qsock` уже создан, пропусти `useradd`.

## 2. Задать параметры и первого администратора

Создай файл окружения:

```bash
sudo nano /etc/qsock.env
```

Добавь значения, заменив логин и пароль администратора:

```ini
Bootstrap__AdminUser=admin
Bootstrap__AdminPassword=replace-with-a-long-unique-password
ConnectionStrings__ChatDatabase="Data Source=/var/lib/qsock/chat.db"
State__Directory=/var/lib/qsock/state
Storage__Directory=/var/lib/qsock/storage
```

Защити файл:

```bash
sudo chown root:root /etc/qsock.env
sudo chmod 600 /etc/qsock.env
```

При первом запуске сервер создаст SQLite-базу и администратора. Переменные `Bootstrap__AdminUser` и `Bootstrap__AdminPassword` не меняют уже созданный аккаунт. После первого запуска их можно удалить из `/etc/qsock.env`.

## 3. Создать systemd-службу

```bash
sudo nano /etc/systemd/system/qsock.service
```

Содержимое:

```ini
[Unit]
Description=Q.Sock Messenger Server
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
User=qsock
Group=qsock
WorkingDirectory=/opt/qsock
EnvironmentFile=/etc/qsock.env
Environment=ASPNETCORE_URLS=http://127.0.0.1:5210
ExecStart=/opt/qsock/Q.Sock.Server
Restart=on-failure
RestartSec=5
UMask=0077

[Install]
WantedBy=multi-user.target
```

Включи службу и проверь локальный health endpoint:

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now qsock
sudo systemctl status qsock --no-pager
curl http://127.0.0.1:5210/health
```

Ожидаемый ответ: `{"status":"ok"}`.

## 4. Включить HTTPS через Caddy

Убедись, что DNS-запись домена указывает на этот сервер и firewall разрешает TCP 80/443. Затем настрой Caddy:

```bash
sudo nano /etc/caddy/Caddyfile
```

```caddy
chat.example.com {
    encode /avalonia/* zstd gzip
    reverse_proxy 127.0.0.1:5210
}
```

Применить конфигурацию и проверить доступ:

```bash
sudo systemctl reload caddy
curl -I https://chat.example.com/avalonia/index.html
```

Открой `https://chat.example.com`. Путь `/health` можно использовать для проверки сервера.

## 5. Настроить передачу звука и видео между разными сетями

Для звонков с мобильного интернета настрой TURN. Если участники видят друг друга в комнате, но камера, микрофон или демонстрация работают только локально, вход в комнату уже работает, а WebRTC может не находить маршрут для медиа.

Если на сервере ещё нет TURN, установи `sudo apt install coturn`. В `/etc/turnserver.conf` задай параметры ниже. Используй свой домен вместо `chat.example.com` и новый случайный секрет, например из `openssl rand -hex 32`.

```ini
listening-port=3478
realm=chat.example.com
use-auth-secret
static-auth-secret=REPLACE_WITH_RANDOM_SECRET
fingerprint
min-port=49160
max-port=49200
no-loopback-peers
no-multicast-peers
no-cli
no-tls
no-dtls
```

Открой в файрволе сервера и панели хостинга TCP и UDP 3478, а также UDP 49160–49200. TURN принимает подключения напрямую. Если сервер за NAT, добавь в coturn `external-ip=ПУБЛИЧНЫЙ_IP/ВНУТРЕННИЙ_IP` и настрой проброс этих портов. При наличии серверного IPv6 домен с записью AAAA тоже должен вести на адрес, где доступен TURN.

В `/etc/qsock.env` добавь тот же секрет:

```ini
WebRtc__Turn__Urls__0=turn:chat.example.com:3478?transport=udp
WebRtc__Turn__Urls__1=turn:chat.example.com:3478?transport=tcp
WebRtc__Turn__Secret=REPLACE_WITH_RANDOM_SECRET
```

Запусти `sudo systemctl enable --now coturn`, затем `sudo systemctl restart qsock`. Если coturn уже был запущен, примени настройку через `sudo systemctl restart coturn`. Проверь звонок с двух сетей, например с ПК по Wi-Fi и с телефона по 4G. Участники должны заново войти в звонок, чтобы получить новые параметры ICE.

## Обновление

Скачай ZIP новой версии во временную папку и подготовь отдельный каталог. После остановки службы переключи каталоги; так старые файлы не останутся рядом с новой версией. Данные в `/var/lib/qsock` не трогай:

```bash
update_dir="/opt/qsock.new.$(date +%Y%m%d%H%M%S)"
backup_dir="/opt/qsock.backup.$(date +%Y%m%d%H%M%S)"
sudo install -d -o root -g root -m 0755 "$update_dir"
sudo unzip -o qsock-server.zip -d "$update_dir"
sudo chmod -R a+rX "$update_dir"
sudo chmod 0755 "$update_dir/Q.Sock.Server"
sudo systemctl stop qsock
sudo mv /opt/qsock "$backup_dir"
sudo mv "$update_dir" /opt/qsock
sudo systemctl start qsock
sudo systemctl status qsock --no-pager
```

Перед обновлением сделай резервную копию `/var/lib/qsock`. Там хранятся база чатов, вложения, ключ JWT и ключи защиты данных. Не удаляй этот каталог при обновлении.
