# LAD и FBD в TIA Portal V21

Для простой дискретной логики используйте LAD или FBD. Для вычислений, циклов и обработки массивов подходит SCL.

- `ReadLadFbd` принимает `softwarePath`, `blockPath` и `network`. Ноль даёт список сетей, номер от 1 возвращает XML FlgNet с элементами и соединениями. Блок должен быть согласован.
- `PreviewLadFbd` строит XML без подключения к TIA. Передайте `name`, `language` и `networks`.
- `CreateLadFbd` требует `--allow-write`. По умолчанию возвращает XML. С `dryRun=false` создаёт и компилирует новый FC или FB в указанной группе, при ошибке компиляции пытается удалить созданный блок. Проект автоматически не сохраняется.

Пример для `CreateLadFbd`

```json
{
  "softwarePath": "PLC_1",
  "groupPath": "",
  "name": "SignalCheck",
  "language": "LAD",
  "networks": [
    {"output": "Lamp", "branches": [["Enable", "!Fault"], ["LampTest"]]},
    {"output": "Ready", "branches": [["!Fault"]]}
  ],
  "dryRun": true
}
```

Лампа горит при разрешении без аварии или при проверке ламп. Внутри ветви действует И, между ветвями ИЛИ, знак `!` означает инверсию. Для FBD замените значение `language` на `FBD`.

До 64 сетей, до 16 ветвей по 16 контактов. Для простой логики создаётся FC. Если хотя бы одной сети нужна память, создаётся FB. Выход каждой сети уникален. Вызов блока, экземплярный DB и подключение тегов выполняются отдельно.

## Сети с памятью

| instruction | branches | control | preset | valueOutput |
|---|---|---|---|---|
| TON, TOF, TP | IN | — | Время в мс, 0…2147483647 | ET, TIME |
| CTU | CU | Сброс R | PV, 0…32767 | CV, INT |
| CTD | CD | Загрузка LD | PV, 0…32767 | CV, INT |
| R_TRIG, F_TRIG | Сигнал для PBox или NBox | — | — | — |
| SR | Установка S | Сброс R1 с приоритетом | — | — |
| RS | Сброс R | Установка S1 с приоритетом | — | — |

`output` задаёт выход BOOL. `valueOutput` необязателен. `instance` задаёт имя статической переменной, по умолчанию Mem_ плюс имя выхода. Каждая сеть получает отдельную память. Входы ветвей и control — локальные BOOL.

```json
{
  "softwarePath": "PLC_1",
  "name": "SignalMonitor",
  "language": "FBD",
  "networks": [
    {"instruction":"TON","branches":[["Enable","!Fault"]],"preset":2000,"output":"Ready","valueOutput":"Elapsed"},
    {"instruction":"CTU","branches":[["Pulse"]],"control":"ClearCount","preset":10,"output":"Reached","valueOutput":"Count"},
    {"instruction":"SR","branches":[["StartBtn"]],"control":"StopBtn","output":"Latched"}
  ],
  "dryRun": true
}
```

## Замена сети

`EditLadFbdNetwork` заменяет всю выбранную сеть согласованного FC или FB. Используйте точный путь блока и номер сети от 1. Для примера выше после создания FB запрос предпросмотра выглядит так

```json
{
  "softwarePath":"PLC_1",
  "blockPath":"SignalMonitor",
  "network":1,
  "replacement":{"instruction":"TON","branches":[["Enable","!Fault"]],"preset":3000,"output":"Ready","valueOutput":"Elapsed"},
  "dryRun":true
}
```

Сравните Before и After. Для применения повторите запрос с тем же replacement, полученным revision и dryRun=false. При изменении блока потребуется новый предпросмотр. Допустимы только уже объявленные Input, Output и Static подходящего типа. Прямые глобальные адреса и произвольные вызовы блоков в новой сети не поддерживаются.

Сервер импортирует изменённый блок через Openness, компилирует и сверяет интерфейс и остальные сети. При сбое проверки пытается вернуть исходный XML. Если восстановление не удалось, не сохраняйте проект, проверьте указанный в ошибке файл. Работайте на копии. Команда не сохраняет проект и не загружает программу в ПЛК.
