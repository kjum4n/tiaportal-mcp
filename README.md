# MCP для Siemens TIA Portal V21

Сервер работает с проектами в Windows через TIA Portal Openness.

- Показывает оборудование, блоки, теги и связи между ними.
- Создаёт FC и FB на [LAD и FBD](docs/lad-fbd.md), заменяет отдельные сети. Поддерживает таймеры, счётчики и триггеры.
- Создаёт блоки из папки с [исходниками SCL](docs/scl.md).
- Импортирует и экспортирует теги и глобальные DB через [Excel](docs/excel.md).
- Компилирует программу и показывает ошибки и предупреждения.

Для редактирования нужен параметр `--allow-write`. Сервер не загружает программу в ПЛК и не управляет его пуском и остановом. Чтение тегов в [PLCSIM Advanced](docs/plcsim.md) пока экспериментальное.

[Установка и настройка(EN)](https://github.com/kjum4n/tiaportal-mcp/blob/93fad9f83f6e66650363beada306b6edf7c0a311/README.md#requirements) · [Исходный проект](https://github.com/heilingbrunner/tiaportal-mcp)
