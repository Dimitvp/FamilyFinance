# FamilyFinance

Лични и семейни финанси за десктоп и Android, по „Умни пари" (Стойне Василев) и по модела на Money Manager.

**Сайт с описание, първи стъпки и изтегляне:** https://dimitvp.github.io/FamilyFinance/ (от папка `site/`, публикува се от `.github/workflows/pages.yml`).

## Структура
| Проект | Отговорност |
|---|---|
| `FamilyFinance.Domain` | Модел без зависимости: пари и валути, членове на семейството, сметки, транзакции, касови бележки и продукти, магазини с имената им в бележката, в банката и колоквиално, купчинки (планирани плащания), инвестиции (ISIN/борса), лична инфлация |
| `FamilyFinance.Application` | Use cases и абстракции (репозитори, четци за импорт) |
| `FamilyFinance.Infrastructure` | EF Core (SQLite локално, PostgreSQL на сървъра), четец на Money Manager експорт |
| `FamilyFinance.Desktop` | Десктоп приложение (Avalonia 12, тъмна тема): транзакции с добавяне/редакция/изтриване, статистика (донът + 6-месечна тенденция), сметки (активи/пасиви/нетна стойност, авариен фонд в месеци), купчинки, филтър по член на семейството, импорт |
| `FamilyFinance.Relay` | Релеен сървър за синхронизацията (Hetzner): пази само шифрирани пакети, без ключове и данни — вж. `docs/security/sync-design.md` |
| `tests/*` | xUnit тестове за всеки слой |

## Стартиране на десктоп приложението (Windows)
```
git clone --recurse-submodules https://github.com/Dimitvp/FamilyFinance.git
cd FamilyFinance
dotnet run --project src/FamilyFinance.Desktop
```
При първото пускане съветникът пита за членовете, сметките и началните категории; експорт от Money Manager може да се внесе от Настройки. Базата е криптирана и е в `%LocalAppData%\FamilyFinance\finance.db`.

## Тестове
```
dotnet test
```

Тестовете ползват само измислени данни. Тестовете на релея срещу PostgreSQL си пускат база в Docker сами (ако Docker
не е пуснат, филтър `--filter Needs!=PostgreSql`).

## С Docker на компютъра
Всичко е от папката на репото; нищо не пипа истинските данни, истинското приложение или sync.svara.bg.

| Какво | Команда |
|---|---|
| Всички тестове в Linux, както в CI (снимките на екраните — в `out\screens`) | `docker compose -f docker/compose.yml run --rm --build tests` |
| Собствен сървър за синхронизация на http://localhost:8090 | `docker compose -f docker/compose.yml up -d --build relay` |
| **Пробно семейство:** сървърът + два прозореца на приложението („компютър“ и „телефон“, с размер на телефон), които се синхронизират помежду си | `powershell -ExecutionPolicy Bypass -File docker\lab.ps1` (с `-Reset` — отначало) |
| Спиране (с `-v` — и данните на пробния сървър) | `docker compose -f docker/compose.yml down -v` |

Пробните копия са в `%LocalAppData%\FamilyFinance-lab\` и в заглавието на прозореца пише „проба“. За пробното семейство
трябва нов запис в приложението за кодове (Google Authenticator и др.) — изтрий го след пробата.


## Инсталиране и обновяване (Windows)

1. Изтегли `SemeyniFinansi-win-Setup.exe` от последния release в GitHub (Releases вдясно на страницата на репото) и го пусни.
   Windows може да покаже „Windows protected your PC“, защото инсталаторът не е подписан: **More info → Run anyway**.
2. Инсталаторът слага „Семейни финанси“ на работния плот и в Start менюто. Не иска администраторски права.
3. **Обновяване:** при всяко стартиране приложението проверява за нова версия и показва лента „Има нова версия → Обнови и рестартирай“.

Данните (`%LocalAppData%\FamilyFinance\finance.db`) са отделно от програмата (`%LocalAppData%\SemeyniFinansi`) — обновяването и деинсталирането не ги пипат.

**Как се прави нова версия:**
1. Промените се правят в клон (`feature/…`, `fix/…`) и се отваря pull request към `main`.
2. `.github/workflows/ci.yml` билдва и пуска всички тестове на PR-а.
3. След merge в `main` (когато се променя `src/`) `.github/workflows/release.yml` прави тестове → `dotnet publish` (win-x64, self-contained) → `vpk pack` → release `v1.0.<номер>` с бележки от commit-ите. Приложението предлага „Обнови“ при следващото стартиране.
