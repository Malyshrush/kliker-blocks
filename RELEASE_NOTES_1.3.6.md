# Kliker Blocks 1.3.6

- Добавлено создание графов по описанию через OpenRouter. Для работы нужен собственный ключ API; описание и справочник блоков передаются сервису.
- Программа проверяет полученный код, исправляет некоторые ошибки формата и при необходимости отправляет модели уточнение с историей ошибок. Число попыток и пауза настраиваются.
- По желанию пользователя диагностика запросов и ответов сохраняется автоматически рядом с программой. Она может содержать введённый текст и полученный код; не делитесь ей без проверки.
- Практическая проверка последней версии с настоящим OpenRouter ещё не выполнена из-за лимита сервиса. Автоматические тесты не гарантируют корректность действий, созданных ИИ: проверяйте граф перед запуском.
- Telegram Bot API передаёт токен в пути HTTPS-запроса. Токен не записывается в граф или журнал; внешняя HTTP-диагностика может видеть полный адрес.
- x86 проверена на 64-разрядной Windows в режиме совместимости; отдельной 32-разрядной машины для проверки не было.

# Kliker Blocks 1.3.6 — English

- Generate graphs from descriptions using OpenRouter. A personal API key is required; the description and block reference are sent to the service.
- The application validates generated code, repairs some formatting errors, and can send correction requests with error history. The number of attempts and the delay are configurable.
- Optional request and response diagnostics are saved automatically beside the application. They may contain the entered text and generated code; review them before sharing.
- The latest version has not yet been tested with the live OpenRouter service because of its rate limit. Automated tests cannot guarantee AI-generated actions: review graphs before running them.
- The Telegram Bot API requires the token in the HTTPS request path. It is not written to graphs or logs; external HTTP diagnostics may see the full address.
- x86 was tested on 64-bit Windows using compatibility mode; a separate 32-bit Windows machine was unavailable.

