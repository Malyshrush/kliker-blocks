# Kliker Blocks

Локальный кандидат 1.3.6 собран; публикация файлов выпуска ещё не завершена.

Local candidate 1.3.6 has been built; publication of release assets is not complete.





**Документы проекта:** [все выпущенные возможности](FEATURES.md) · [реестр ошибок и регрессий](BUG_REGISTRY.md) · [правила сопровождения](AGENTS.md).



Выпуск 1.3.5 опубликован.

Release 1.3.5 is published.

**Сайт:** https://malyshrush.github.io/kliker-blocks-site/ · **Скачать выпуск:** https://github.com/Malyshrush/kliker-blocks/releases/tag/v1.3.5 · **Вопросы и графы:** https://github.com/Malyshrush/kliker-blocks-site/discussions

Выпуск 1.3.5: Десять новых блоков для создания, копирования, перемещения, удаления и скрытия файлов и папок, проверки путей, загрузок и ZIP.

Текущий выпуск: **1.3.5**.

Для Windows доступны x64 и x86 установщики и переносимые сборки.

![Визуальный редактор Kliker Blocks](screenshots/editor-ru.png)

![Встроенная справка и копируемый пример графа](screenshots/help-ru.png)

![Добровольная поддержка проекта](screenshots/support-ru.png)

Kliker Blocks 1.3.5 — публичная бета визуального редактора сценариев для Windows. При первом запуске, до редактора и демонстрации, выберите английский или русский язык. Выбор сохраняется; сменить язык позже можно в меню «Настройки → Языки».

## Установка

В папке выпуска есть установщики `KlikerBlocks-Setup-1.3.5-x64.exe` и `KlikerBlocks-Setup-1.3.5-x86.exe`, а также переносимые ZIP-сборки для обеих архитектур. На 64-разрядной Windows выбирайте x64, на 32-разрядной — x86. Установщик сам выбирает английский или русский язык интерфейса по языку Windows. Можно выбрать папку, значок на рабочем столе, автозапуск и запуск после установки.

В меню «Сценарий → Автозапуск и расписание сценариев» можно выбрать граф для запуска при входе в Windows и задержку 0–3600 секунд. Расписания Windows запускают сохранённые графы один раз или ежедневно с точностью до секунды, каждый в отдельном экземпляре программы. Для работы пользователь должен войти в Windows. «Справка → Проверить обновления» находит более новый выпуск на GitHub, скачивает установщик для текущей архитектуры, проверяет SHA-256 и создаёт резервную копию открытого графа перед установкой. Новые графы сохраняются в «Документы\Kliker Blocks»; старые .klb и настройки не входят в установочный пакет. «Файл → Проверить совместимость графа» проверяет .klb без его изменения. При наведении на тонкую связь появляется маркер; область её клика увеличена.

В журнале основного и отдельного окна «Перенос строк» меняет только отображение длинных записей. Справка показывает копируемый код графа в отдельной панели. Смешанный текст с вычислениями задаётся как `=[($counter+2)*3]& па \&`: при `counter=1` результат — `9 па &`.

Условие внутри вычисления: `=[if (${counter}+2)*3<10 then "Правда" else_if 35>25 then 22 else 33]`. Можно повторять `else_if`; `else` необязателен. `=[if $counter<10]` возвращает `TRUE` или `FALSE`. Чтобы одновременно вывести результат и сохранить его, пишите `=[if $counter<10 then "мало" else "много"] => ${xxx}& следующий текст`. Переменная `xxx` создаётся при необходимости; невыбранные ветки не вычисляются. Имена переменных подчиняются правилу A–Z, a–z, 0–9 и `_`.

В блоке «Выбрать вариант» нажимайте Enter между вариантами. В коде Kliker Blocks они находятся в одной строке `value "Options"`, где настоящий перенос показан как `\n`; редактор нормализует Windows `\r\n` до `\n`. Запись `\&` в свойствах означает буквальный знак `&` после вычисления шаблона, поэтому код графа показывает её как `\\&`: обратная косая черта экранируется ещё раз для строкового значения кода.

Блоки «Запросить текст», «Вопрос с кнопками» и «Выбрать вариант» позволяют задать заголовок окна, его экранные координаты X/Y, ширину и высоту. Оставьте оба X и Y пустыми для размещения по центру экрана; заполните оба поля для точной позиции. Пустые размеры автоматически подбираются под содержимое. Явная ширина: 360–3000 пикселей. Явная высота: 185–3000 для ввода, 180–3000 для вопроса с кнопками и 260–3000 для выбора варианта. Координаты блока на графе к положению диалогового окна отношения не имеют.

## Редактор и запуск

- Блоки «Дождаться элемента» и «Действие с элементом» работают с доступными элементами окон Windows через UI Automation. Макрос может записать семантический клик и подготовить эти блоки; при отсутствии доступного элемента используется координатный клик.
- Блок «Ожидать событие» реагирует на появление или закрытие окна и на изменение файла. Точка останова перед блоком, окно переменных, шаг и продолжение помогают отладить сценарий.
- Блоки HTTP POST и «Поле JSON» отправляют данные выбранному сервису и извлекают поля ответа. «Запустить сценарий» передаёт дочернему графу входы и возвращает выбранные выходные переменные.
- В свойствах блока теперь отдельно меняются форма, размер, заливка и прозрачность точек входа и выхода. У связи можно настроить размер наконечника и расстояния изгибов от обоих блоков. При нулевых отступах и свободном пути связь прямая. Подпись «Далее» у выходной точки скрыта.
- Соединяйте блоки на поле или редактируйте тот же граф через переключатель «Код Kliker Blocks».
- Входная синяя точка и выходные красные точки лежат на контуре блока; положение каждой можно изменить в «Оформлении блока». Там же задаются форма, заливка и окантовка. Вид можно сохранить для одного блока или сделать стандартным для всех блоков данного типа.
- Связи со стрелкой обходят остальные блоки. Щёлкните связь, чтобы выбрать наконечник, сплошную или прерывистую линию, цвет, прозрачность и толщину. Индивидуальные настройки сохраняются в проекте и в текстовом коде графа.
- Щёлкните ЛКМ по пустому полю: зелёная точка покажет место вставки следующего блока. Если блоки выделены, этот щелчок перенесёт их в точку с сохранением расстояний. ПКМ по пустому полю снимает выделение и убирает точку. Если точки нет, новые блоки размещаются по очереди.
- Значок стрелки в редакторе открывает граф в отдельном окне; значок стрелки у журнала открывает в отдельном окне тот же живой журнал.
- Запускайте, ставьте на паузу и останавливайте сценарий из редактора, компактной панели или трея. Доступны один проход и повторение до остановки.
- Встроенная справка содержит разделы, поиск, описание каждого блока и копируемый граф примера для режима «Код Kliker Blocks». Перед применением примера сохраните свой проект: код заменит текущий граф.
- Демонстрация «Что я умею» использует собственный документ Блокнота, рисует в Paint и показывает анализ цвета. Текст и речь следуют выбранному языку интерфейса. Действия с рабочим столом начинаются только после согласия пользователя. Она не требует машинного перевода.

## Файлы и внешние программы

Блок «Запустить файл» принимает абсолютный или относительный путь. Кнопка выбора показывает установленные программы из меню «Пуск» и системного каталога; также можно открыть любой существующий файл через Проводник. Аргументы, ожидание и таймаут задаются в свойствах блока. Ярлык `.lnk` может не возвращать процесс для ожидания.

## Перевод

Блоки перевода остаются в редакторе, но базовая сборка не содержит Python и языковых моделей. Для сетевого перевода нужен отдельно запущенный сервис LibreTranslate. Офлайн-перевод можно установить для выбранной языковой пары через меню «Настройки → Языки» после подтверждения загрузки. Направление перевода важно; для обратного направления может потребоваться отдельная модель.

## Поддержать проект

Поддержка добровольна. В меню программы «Поддержать проект» и [на сайте](https://malyshrush.github.io/kliker-blocks-site/#support) размещены предоставленные автором пять QR-кодов: USDT для сетей TON, TRC20, ERC20 и Solana, а также Сбербанк. Перед переводом проверьте сеть и данные получателя, считанные из QR-кода.

| USDT · TON | USDT · TRC20 | USDT · ERC20 |
|:---:|:---:|:---:|
| ![QR USDT TON](Assets/Support/usdt-ton.png) | ![QR USDT TRC20](Assets/Support/usdt-trc20.png) | ![QR USDT ERC20](Assets/Support/usdt-erc20.png) |

| USDT · Solana | Сбербанк / Sberbank |
|:---:|:---:|
| ![QR USDT Solana](Assets/Support/usdt-sol.png) | ![QR Сбербанк](Assets/Support/sberbank.jpg) |

## Данные и безопасность

Имена пользовательских переменных и массивов: латинские буквы, цифры и `_`, первый символ — буква или `_`. Примеры: `user_name`, `count_2`. При работе с окнами и файлами сначала сохраните свои данные. Kliker Blocks не удаляет пользовательские сценарии при выпуске новой версии.

## Проверки

Перед публикацией выполняются сборка, `--self-test`, `--localization-audit` и практические проверки доступных Windows-интеграций. Каждый выпуск размещается в отдельной папке `publish-vNN`.

## История изменений

Выпуск 1.2.8 исправляет открытие и сохранение состояния заметок и добавляет четыре блока подсчёта символов и редактирования текстовых файлов, включая удаление строк по условиям.

Выпуск 1.2.9 добавляет редактор снимка с изменением границ, фигурами, линиями по точкам, вводом текста на месте и сохранением PNG.

Выпуск **1.2.7** добавляет копирование текста из журнала, выбор путей и вставку переменных в свойствах блоков, а также читаемые подписи на поле.

В **1.2.6** появилось меню «База графов» с семью сценариями, подсказками и тестовыми файлами. Исправлено падение после выбора области в экранном меню. Графы можно [скачать отдельно](https://malyshrush.github.io/kliker-blocks-site/graphs.html#ready-graphs).

Версия **1.2.5** добавляет экранное меню с настраиваемой горячей клавишей и пользовательскими графами, заметки с форматированием текста и изображением, управление заметками из графа, перемещение индикатора и удаление лишних блоков «Старт».

Версия 1.2.4 добавляет отмену и повтор действий в графе, ожидание текста на экране через локальный OCR, извлечение фрагмента регулярным выражением и создание своей подпрограммы из выделенной группы блоков. Установщик больше не подставляет автоматически прежний каталог, который может быть защищён Windows. Версия 1.2.3 добавила OCR для сканированных PDF, GIF и WebP, сворачиваемую панель блоков и улучшенное расположение точек.

## English

Kliker Blocks 1.3.5 is a public beta visual scenario editor for Windows. Connect blocks for logic, input, desktop control, files, screenshots, speech and logging, or edit the same graph as code. The interface and built-in Help are available in English and Russian. Each block has a copyable example graph.

Release 1.3.5: Ten new blocks for file and folder operations, path checks, downloads and ZIP archives.

Current release: **1.3.5**.

Windows x64 and x86 installers and portable builds are available.

Download the [latest installer or portable build](https://github.com/Malyshrush/kliker-blocks/releases/tag/v1.3.5). Read the [website and searchable block catalog](https://malyshrush.github.io/kliker-blocks-site/), or join the [community discussions](https://github.com/Malyshrush/kliker-blocks-site/discussions) for help, bug reports, ideas and shared graphs.

The release folder contains separate x64 and x86 installers and self-contained portable ZIPs. Choose x64 for 64-bit Windows and x86 for 32-bit Windows. Both installers offer a destination folder, desktop shortcut, autostart and launch-after-install options.

Translation blocks are optional: the lightweight build does not bundle Python or language models. Configure an external service or install selected offline language pairs after confirmation. See the built-in Help before sending text to a service.

Supporting the project is voluntary. The app and [website](https://malyshrush.github.io/kliker-blocks-site/#support) show five author-supplied QR codes: USDT on TON, TRC20, ERC20 and Solana, plus Sberbank. Verify the network and recipient details decoded from a QR before sending.


### Release history

Release 1.2.8 fixes opening notes and detecting changes, and adds four blocks for counting characters and editing text files, including conditional line deletion.

**1.2.6** adds a Graph library menu with seven examples, on-canvas hints, and test files. It also fixes the screen menu crash after selecting an area. [Download the examples separately](https://malyshrush.github.io/kliker-blocks-site/graphs.html#ready-graphs).

Version **1.2.5** adds a screen menu with a configurable hotkey and user graphs, notes with rich text and images, graph controls for notes, a draggable indicator and deletion of extra Start blocks.

Version 1.2.4 adds graph undo and redo, a block that waits for text found by local OCR, regular-expression text extraction and reusable subroutines created from selected block groups. The installer no longer automatically reuses a previous folder that Windows may protect. Version 1.2.3 added OCR for scanned PDFs, GIF and WebP, a collapsible block palette and improved connector placement.

Release 1.2.9 adds a screenshot editor with resizable selection, shapes, point-based lines, inline text and PNG saving.

Version **1.2.7** adds selectable journal text, path and variable pickers in block properties, and improved block captions.






