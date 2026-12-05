# Kliker Blocks 1.3.5

- «Создать файл» и «Создать папку» подготавливают место для результатов. Блок «Если файл или папка существует» помогает выбрать следующую ветку графа.
- «Копировать файл» и «Переместить или переименовать файл» передают новый путь следующим блокам. При совпадении имён существующие файлы сохраняются.
- «Скачать файл по URL» сохраняет ответ HTTP/HTTPS на диск. «Упаковать или распаковать ZIP» собирает архив из файла или папки либо извлекает его в новую папку. Лимиты составляют 512 МиБ данных и 10 000 элементов ZIP.
- «Удалить файл» удаляет один указанный файл без корзины. «Скрыть файл» и «Скрыть папку» управляют атрибутом Windows «Скрытый». Выберите «Нет», чтобы вернуть обычную видимость.
- Все блоки описаны во встроенной справке на русском и английском с копируемыми примерами графов.

Telegram Bot API передаёт токен в пути HTTPS-запроса. Токен не записывается в граф или журнал. Внешняя HTTP-диагностика может видеть полный адрес.

# Kliker Blocks 1.3.5

- Create file and Create folder prepare output paths. If file or folder exists selects the next graph branch.
- Copy file and Move or rename file return the new path for later blocks. Existing destination files are preserved.
- Download file from URL saves an HTTP/HTTPS response. Create or extract ZIP packs a file or folder, or extracts into a new folder. Limits are 512 MiB of data and 10,000 ZIP entries.
- Delete file permanently removes a single specified file. Hide file and Hide folder manage the Windows Hidden attribute. Select No to restore normal visibility.
- The built-in Russian and English help includes a copyable graph for each block.

The Telegram Bot API requires the token in the HTTPS request path. The app keeps the token out of graphs and logs. External HTTP diagnostics may see the full address.
