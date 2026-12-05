# Kliker Blocks 1.3.4 — выпуск

При обрыве загрузки обновления приложение повторяет скачивание до трёх раз. Если соединение не восстанавливается, показывается понятное сообщение. Перед запуском установщика по-прежнему проверяются размер и SHA-256. Уже установленную старую версию это исправление не меняет; для перехода на 1.3.4 установщик можно скачать вручную.

Telegram Bot API требует передачу токена в пути HTTPS-запроса. Токен не записывается в граф или журнал; внешняя HTTP-диагностика может видеть адрес.

# Kliker Blocks 1.3.4 — release

If an update download is interrupted, the app retries up to three times. If the connection cannot be restored, it shows a clear error. Installer size and SHA-256 are still checked before launching. Existing older installations are not changed by this fix; download the 1.3.4 installer manually to update.

Telegram Bot API requires the bot token in the HTTPS request path. The token is not stored in graphs or logs; external HTTP diagnostics may see the address.

