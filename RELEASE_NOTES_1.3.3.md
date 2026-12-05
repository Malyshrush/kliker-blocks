# Kliker Blocks 1.3.3 — локальный кандидат

Эта сборка предназначена для локальной проверки и ещё не опубликована.

- Редактор снимков: копирование изображения или выделенной области в буфер, отдельная кнопка у области, отмена выделения и регулируемое скругление углов фигур.
- Справка показывает подтверждение после успешного копирования графа.
- Telegram: именованные боты с локально защищёнными токенами, выбор бота в каждом блоке, отдельные блоки личного аккаунта и подключённого бизнес-бота, HTML-виджеты и примеры.
- Виджеты в рабочей среде Telegram доступны только в личном чате с ботом; внешняя сеть в виджете недоступна, запросы виджета к боту программой пока не обрабатываются. Личный бизнес-бот отправляет заданные сообщения и самостоятельно не отслеживает входящие.
- Токен Telegram Bot API передаётся в пути HTTPS-запроса к Telegram по требованию этого API. Он не записывается в граф и журнал; при включённой внешней HTTP-диагностике полный адрес может быть ей доступен.

# Kliker Blocks 1.3.3 — Local candidate

This build is for local review and has not been published.

- Screenshot editor: copy the full image or a selected area, use the area's copy button, undo the selection, and adjust rounded shape corners.
- Help confirms successful copying of an example graph.
- Telegram: named bots with locally protected tokens, per-block bot selection, separate personal account and connected business bot blocks, HTML widgets and examples.
- In Telegram production, widgets are currently available only in private chats with the bot; external networking is unavailable inside widgets, and widget requests to the bot are not handled by this app. The personal business bot sends configured messages and does not monitor incoming messages.
- The Telegram Bot API requires the bot token in the HTTPS request path. It is not stored in graphs or logs; external HTTP diagnostics, if enabled, may see the full address.
