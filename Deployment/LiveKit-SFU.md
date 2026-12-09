# Звонки через LiveKit SFU

SFU принимает и пересылает аудио и видео участников. Само приложение Q.Sock остаётся сервером аккаунтов, чатов и прав. Ключ LiveKit хранится только на сервере Q.Sock; клиент получает короткоживущий токен комнаты.

## Docker Compose

Для демонстрационного Compose-стека используйте overlay `docker-compose.livekit.yml`. Задайте переменные в `.env` рядом с compose-файлом или в окружении:

```dotenv
QSOCK_LIVEKIT_PUBLIC_URL=wss://rtc.example.com
QSOCK_LIVEKIT_API_KEY=qsock_local
QSOCK_LIVEKIT_API_SECRET=<случайный секрет не короче 32 байт>
```

Сгенерируйте секрет командой `openssl rand -hex 32`. Не добавляйте `.env` в Git. Запуск:

```bash
docker compose -f docker-compose.yml -f docker-compose.livekit.yml up -d --wait
```

LiveKit публикует WebSocket/API порт 7880 только на loopback хоста, чтобы его можно было проксировать по TLS. Публичный адрес `rtc.example.com` направьте HTTPS-прокси на `127.0.0.1:7880`, включив WebSocket upgrade. Порт 7881/TCP и диапазон 50000–50100/UDP должны быть открыты в firewall и панели хостинга. Если UDP-диапазон меняете, поменяйте его одновременно в конфигурации LiveKit и пробросе портов Compose.

Пример отдельного сайта Caddy:

```caddy
rtc.example.com {
    reverse_proxy 127.0.0.1:7880
}
```

## Отдельный сервер Q.Sock

Если Q.Sock уже запущен через systemd, LiveKit можно запустить отдельным контейнером на Linux. Сохраните конфигурацию в `/etc/livekit/qsock.yaml` и ограничьте доступ к файлу через `chmod 600`.

```yaml
port: 7880
bind_addresses: ["127.0.0.1"]
rtc:
  tcp_port: 7881
  port_range_start: 50000
  port_range_end: 50100
  use_external_ip: true
keys:
  qsock_local: REPLACE_WITH_RANDOM_SECRET
```

```bash
sudo docker run -d --name qsock-livekit --restart unless-stopped --network host \
  -v /etc/livekit/qsock.yaml:/etc/livekit.yaml:ro \
  livekit/livekit-server:v1.13.11 --config /etc/livekit.yaml
```

Настройте Caddy и firewall, как в примере выше. В окружении службы Q.Sock (например, в `/etc/qsock.env`) задайте те же ключи и адреса:

```ini
LiveKit__Url=wss://rtc.example.com
LiveKit__ServiceUrl=http://127.0.0.1:7880
LiveKit__ApiKey=qsock_local
LiveKit__ApiSecret=<тот же случайный секрет>
```

Примените параметры командой `sudo systemctl restart qsock`.

При другой схеме сети замените `LiveKit__ServiceUrl` на внутренний HTTP-адрес LiveKit API, доступный только серверу Q.Sock. Не используйте в нём публичный клиентский адрес, если тот завершает TLS на прокси, который не проксирует LiveKit Twirp API.

После включения LiveKit новые звонки используют SFU. Если настройки отсутствуют, сервер использует P2P. После развёртывания проверьте подключение двух клиентов из разных сетей, двустороннее аудио, видео, демонстрацию экрана и завершение звонка. Q.Sock подписывает токены локально. Само соединение с медиасервером устанавливает клиент.

## Сеть и безопасность

Клиентам нужен адрес `wss://` с действующим TLS-сертификатом. Кроме HTTPS/WebSocket, откройте WebRTC порты LiveKit: TCP 7881 и UDP 50000–50100. Это диапазон, заданный в нашем Compose overlay. LiveKit по умолчанию рекомендует публичный домен, TLS-прокси для WebSocket/API и доступные извне UDP-порты; при сетях, блокирующих UDP, может потребоваться отдельная настройка TURN/TLS. См. [официальную схему развёртывания](https://docs.livekit.io/transport/self-hosting/deployment/) и [список портов и требований firewall](https://docs.livekit.io/transport/self-hosting/ports-firewall/).
