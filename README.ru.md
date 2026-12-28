# Switch-SMAPI

[English](README.md) | **Русский** | [Українська](README.uk.md) | [中文](README.zh.md)

[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Upstream SMAPI](https://img.shields.io/badge/upstream%20SMAPI-4.5.2-green.svg)](https://github.com/Pathoschild/SMAPI)
[![Target](https://img.shields.io/badge/target-Switch%20V2%20(Mariko)%20%7C%20HOS%2023.6.0-red.svg)](#целевое-окружение)

> **Примечание о форке**
> Это форк [jackson-72811/Switch-Smapi](https://github.com/jackson-72811/Switch-Smapi), который ведёт
> [DreadLord025](https://github.com/DreadLord025/Switch-Smapi). Изначально проект делался и проверялся для
> **Nintendo Switch V2 (Mariko)** на прошивке **23.6.0** с кастомной прошивкой **UltraNX 3.1 R4**
> (на базе Atmosphere 1.12.3) и игрой **Stardew Valley 1.6.15.13** (Global `0100E65002BB8000` /
> Japan `01009DF004CBC000`). Теперь он **переработан в встраиваемый плагин для утилиты
> [StardewMAPI-nx](https://github.com/DreadLord025/StardewMAPI-nx)**, а не только в параллельный модуль
> Atmosphere `exefs/subsdk9`. См. раздел [Режим встраиваемого плагина](#режим-встраиваемого-плагина).

## Зачем нужен этот форк

Исходный Switch-Smapi пытался внедрить нативный ARM64-бутстрап как `subsdk9`, захукать Mono и загрузить
SMAPI с managed-модами в официальную Switch-версию игры. В ходе аудита мы доказали, что **Stardew Valley
1.6.15.13 на Switch скомпилирована BRUTE в нативный C++ и не содержит Mono-рантайма или managed-сборок**
(в процессе только `main` + `sdk` NSO). На этой версии бутстрап может лишь безопасно выйти после записи лога;
загружать SMAPI-моды он не может.

Форк сохраняет и развивает полезную часть работы:

- полный аудит исходного загрузчика (~20 реальных багов исправлено: текстовый `main.npdm`-заглушка, неверная
  магия MOD0, сломанные права на запись кода, сломанная сборка managed и упаковка);
- **публичный API оригинального SMAPI 4.5.2**, вендоренный и собранный в совместимый `StardewModdingAPI.dll`
  шим, плюс дословный `SMAPI.Toolkit.CoreInterfaces.dll`;
- нативный движок хуков, патчер NPDM, инструменты упаковки/установки и документация;
- чистый интерфейс для использования в качестве **встраиваемого плагина** в StardewMAPI-nx.

Чтобы реально запускать SMAPI-моды на Switch, используйте **StardewMAPI-nx**: утилита собирает homebrew NRO
из вашей собственной десктопной копии Stardew Valley 1.6.15.x с Mono AOT, MonoGame DesktopVK + Mesa NVK
(Vulkan) и заранее вшитыми модами. Этот репозиторий поставляет для неё встраиваемый слой совместимости SMAPI
и правила загрузки модов.

В составе **StardewMAPI-nx 1.1.0 (stable)** встроенный слой также получает dirty-tracked watchers, инкрементальные снапшоты инвентаря/сундуков, более лёгкое поднятие событий, троттлинг повторяющихся ошибок модов (одинаковые ошибки пишутся в лог раз в 10 с) и опциональный профайлер обновлений/хендлеров.

## Целевое окружение

| Параметр | Значение |
|---|---|
| Консоль | Nintendo Switch V2 (Mariko) |
| Прошивка | HOS 23.6.0 |
| CFW | UltraNX 3.1 R4 (на базе Atmosphere 1.12.3, патч SDMMC) |
| Игра | Stardew Valley 1.6.15.13 (Global `0100E65002BB8000`, Japan `01009DF004CBC000`) |
| Сборка игры | BRUTE C++ `main` (build ID `e7f845093e8cbc68dacf011ccb620d66`) |

## Оригинальный SMAPI 4.5.2

Оригинальный [SMAPI](https://github.com/Pathoschild/SMAPI) тега **4.5.2** (коммит
`821167e5c511bf3a2d98f604e5e838561c469219`) вендорен в `upstream/SMAPI/` и интегрирован так:

- `src/compat/SMAPI.Toolkit.CoreInterfaces/` дословно компилирует upstream-интерфейсы в
  `SMAPI.Toolkit.CoreInterfaces.dll` (4.5.2.0).
- `src/compat/StardewModdingAPI/` собирает публичный API 4.5.2 (`IModHelper`, `Mod`, `SButton`,
  `SemanticVersion`, `Translation`, события, энумы, утилиты) и адаптеры к внутреннему движку;
  `0Harmony.dll` — рантайм-сборка из upstream SMAPI.
- `src/managed/SwitchSMAPI/` — ядро (загрузчик модов, реестр, события, ввод, контент/данные/переводы,
  эмуляция платформы, логирование).

## Основные исправления

Полный отчёт: [docs/AUDIT.md](docs/AUDIT.md). Ключевое:

- Удалён невалидный текстовый `main.npdm` (Horizon отклонял бы запуск игры).
- Исправлены смещения и биты FsAccessFlag в патчере NPDM (проверено на выводе `npdmtool`).
- Исправлена магия MOD0 (`0x30444F4D`), перечисление модулей и границы поиска экспортов.
- Запись кода через `svcSetMemoryAttribute` заменена на RW-alias (`svcMapProcessMemory` + handle процесса),
  сброс кэшей и проверку переносимого пролога; пул заглушек перенесён в `.text`.
- Исправлена нативная сборка (`-fPIE`, `ELF2NSO`, релокации) и managed-сборка (ссылки XNA, полифилы
  netstandard2.0, копирование `0Harmony.dll`).
- Исправлены пути упаковки (`sdmc:/SMAPI/`), добавлены `StardewModdingAPI.dll` / CoreInterfaces, безопасный ZIP.
- Исправлены зависимости модов (циклы/дубликаты), резолвер сборок, проверка путей, ротация логов, опрос ввода,
  неоднозначности рефлексии, аллокации событий и др.

## Структура репозитория

```
Switch-Smapi/
├── atmosphere/                       Заглушки Atmosphere (только legacy-режим)
├── src/native/                       ARM64 C++ бутстрап (legacy Atmosphere-модуль)
├── src/managed/SwitchSMAPI/          Ядро C#
├── src/compat/StardewModdingAPI/     SMAPI 4.5.2 compat-шим
├── src/compat/SMAPI.Toolkit.CoreInterfaces/  Upstream-интерфейсы
├── upstream/SMAPI/                   Исходники upstream SMAPI 4.5.2
├── docs/AUDIT.md, ARCHITECTURE.md    Аудит и архитектура
├── tools/                            Упаковка, установщик, NPDM-патчер
└── mods/SampleMod/                   Пример мода
```

## Сборка

Нужны .NET SDK 8+ (проверено на 10.0.401), Python 3, Docker или devkitPro devkitA64 для нативной сборки.

```bash
# 1. Reference-сборки для компиляции (только метаданные)
python3 tools/fetch_reference_assemblies.py

# 2. Managed-движок + SMAPI 4.5.2 compat
dotnet build src/managed/SwitchSMAPI.sln --configuration Release

# 3. Нативный бутстрап (Docker)
docker run --rm -v "$PWD/src/native:/work" -w /work devkitpro/devkita64:latest \
  bash -lc '. /etc/profile.d/devkit-env.sh && make -j4'

# 4. Опционально ZIP (legacy Atmosphere-раскладка)
python3 tools/package_mod.py --version 1.0.0
```

Подробности и генерация NPDM из своего дампа — в [BUILDING.md](BUILDING.md).

## Режим встраиваемого плагина

В **StardewMAPI-nx** этот репозиторий подключён git-submodule `external/Switch-Smapi`.
Embedded-профиль использует:

- `StardewModdingAPI.dll`, `SMAPI.Toolkit.CoreInterfaces.dll`, `0Harmony.dll`, `Newtonsoft.Json.dll`;
- правила манифестов/семантических версий и семантику загрузчика модов;
- метаданные для оффлайн-патчера IL (Harmony-патчи применяются до AOT).

Atmosphere-специфичные части (`src/native` subsdk9-бутстрап, `main.npdm`, IPS-генератор, раскладка `exefs`,
`tools/package_mod.py`/`install.py`) в embedded-режиме **не используются** — их заменяют лаунчер
StardewMAPI-nx, тулчейн Mono AOT и оффлайн-патчер. Планируемые профиль/экспорт описаны в родительском
репозитории (`docs/research/switch-smapi-embedded.md`).

## Лицензия

MIT — см. [LICENSE](LICENSE). Вендоренный SMAPI сохраняет собственную лицензию (`upstream/SMAPI/LICENSE.txt`).

## Благодарности

Особая благодарность всем, чей труд сделал этот проект возможным:

- **Эрику «ConcernedApe» Барону** и команде Stardew Valley — за саму игру, одну из самых любимых в мире.
- **Pathoschild и контрибьюторам SMAPI** — за оригинальный Stardew Modding API, документацию, тулкит и
  экосистему модов.
- **Оригинальному автору Switch-Smapi (jackson-72811)** — за первоначальный каркас и идеи порта на Switch.
- **Sickhead Games** — за консольные порты MonoGame и BRUTE; их работа лежит в основе официальной Switch-версии,
  хотя наш проект не использует их проприетарные инструменты.
- **Команде MonoGame** — за открытый фреймворк и бэкенд DesktopVK/Vulkan.
- **Команде Atmosphere-NX и UltraNX (redraz)** — за CFW, благодаря которой возможны homebrew и это исследование.
- **devkitPro, libnx, switch-tools, Mesa/NVK и SDL2** — за открытый homebrew-тулчейн.
- **Andreas Pardeike (pardeike) и контрибьюторам Harmony/MonoMod** — за библиотеку патчинга.
- **exelix11 (mono-nx) и JohnUzoka (mono-nx / terrabuilder-nx)** — за доказательство, что .NET-игры можно
  запускать на Switch homebrew через Mono AOT.
- **StardewModders (mod-reference-assemblies)** — за публичные reference-сборки для CI.
- Всем авторам модов и тестерам в сообществах Stardew Valley и Switch homebrew.

Спасибо за ваш труд! ❤️
