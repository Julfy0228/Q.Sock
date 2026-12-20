# Разработка плагинов Q.Sock

Руководство для ветки `next`. Плагин — доверенная .NET-сборка, загружаемая сервером при запуске. Клиент получает декларативный интерфейс через HTTP/JSON, а не исполняет DLL. Серверный плагин не должен ссылаться на `Q.Sock.Server.dll`: публичные контракты находятся в `Q.Sock.Shared.Plugins`.

> Статус: для 0.3.1 реализованы метаданные и проверка версии Shared, декларативные настройки и управление плагинами через /admin. Отдельной версии Plugin API и универсального маршрута ресурсов пока нет. `SchemaVersion` используется веб-клиентом.

## 1. Именование и версии

| Объект | Пример |
| --- | --- |
| Репозиторий | `Q.Sock.Plugins.Moodle` |
| Проект | `Moodle/Moodle.csproj` |
| Namespace | `Q.Sock.Plugins.Moodle` |
| Точка входа | `MoodlePlugin` |
| AssemblyName | `Moodle` |
| DLL при сборке | `Moodle.dll` |
| DLL релиза | `Moodle-1.2.0.dll` |
| Внутренний ID | `moodle` |

Используйте короткое имя без `Q.Sock.Plugins.` в имени проекта, сборки и устанавливаемого файла. ID должен быть стабильным, уникальным и соответствовать `^[a-z][a-z0-9-]{0,62}$`. Не включайте версию в ID, namespace, имя сборки или путь API.

Версию задавайте один раз свойством `<Version>` в `.csproj` (SemVer, например `1.2.0` или `1.2.0-beta.1`). SDK генерирует стандартные `AssemblyVersion`, `AssemblyFileVersion`, `AssemblyInformationalVersion`. Последний может содержать суффикс `+` с хешем коммита: это допустимо для диагностики, но имя релизного файла берётся из версии релиза. `<Company>` задаёт `AssemblyCompanyAttribute`; `<Authors>` используется как метаданные пакета и сам по себе не является атрибутом автора сборки.

```csharp
using System.Reflection;

var version = typeof(MoodlePlugin).Assembly
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
    .InformationalVersion;
```

Версия файла в имени — для администратора; загрузчик не разбирает её. Различайте версию плагина (SemVer), совместимость с конкретной версией Shared/сервера (проверяется ссылка на Shared, совместимость поведения фиксируется в документации релиза) и `SchemaVersion` JSON-интерфейса (сейчас `1`). Отдельный `ApiVersion` — возможное будущее расширение, не часть действующего контракта.

## 2. Структура и минимальный проект

```text
Hello/
  Hello.csproj
  HelloPlugin.cs
  Resources/
    logo.svg
  dependencies/
    Q.Sock.Shared.dll    # локальная зависимость для компиляции
```

Для сложного плагина добавьте `Services/`, `Data/`, `Migrations/`, `Resources/` и отдельный проект тестов. Исходники основного репозитория не нужны для сборки DLL.

Возьмите совместимую `Q.Sock.Shared.dll` из [релизов Q.Sock](https://github.com/Julfy0228/Q.Sock/releases) с тегом `shared/v*` (не из произвольного latest-релиза сервера). Не храните скачанную DLL в Git; фиксируйте версию Shared в конфигурации CI или документации. Пример `Hello.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <AssemblyName>Hello</AssemblyName>
    <RootNamespace>Q.Sock.Plugins.Hello</RootNamespace>
    <Version>1.0.0</Version>
    <Company>Example</Company>
    <Description>Example plugin for Q.Sock</Description>
    <QSockSharedDll Condition="'$(QSockSharedDll)' == ''">$(MSBuildProjectDirectory)/dependencies/Q.Sock.Shared.dll</QSockSharedDll>
  </PropertyGroup>
  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
    <Reference Include="Q.Sock.Shared">
      <HintPath>$(QSockSharedDll)</HintPath>
      <Private>false</Private>
    </Reference>
    <EmbeddedResource Include="Resources/**/*" />
  </ItemGroup>
</Project>
```

Shared остаётся без зависимости от ASP.NET Core; конкретный серверный плагин использует ASP.NET Core для HTTP и DI. Не включайте копию Shared в поставку плагина — сервер предоставляет свою сборку. Для EF Core используйте версию, совместимую с сервером (на момент написания `10.0.16`).

## 3. Шаблон: простой плагин со списком

`HelloPlugin.cs` — один публичный неабстрактный наследник `ServerModule` с публичным конструктором без параметров. Alias сокращает запись обобщённого типа, это не отдельный контракт.

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Q.Sock.Shared.Plugins;
using ServerModule = Q.Sock.Shared.Plugins.ServerModule<
    Microsoft.Extensions.DependencyInjection.IServiceCollection,
    Microsoft.Extensions.Configuration.IConfiguration,
    Microsoft.AspNetCore.Routing.RouteGroupBuilder>;

namespace Q.Sock.Plugins.Hello;

public sealed class HelloPlugin : ServerModule
{
    public override ModuleManifest Manifest { get; } = new(
        "hello", "Hello", 1,
        [new ModuleScreen(
            "home", "Приветствие", "list",
            "/api/modules/hello/home", [],
            Icon: "ExtensionOutlined")]);

    public override void MapEndpoints(RouteGroupBuilder routes)
    {
        routes.MapGet("/home", () => new ModuleScreenData(
            Items: [new ModuleListItem("Привет!", "Плагин работает.")],
            Kind: "list"));
    }
}
```

Сборка из корня проекта `Hello/`:

```powershell
dotnet build Hello.csproj -c Release
Copy-Item bin/Release/net10.0/Hello.dll Hello-1.0.0.dll
```

Или передайте путь к DLL параметром `-p:QSockSharedDll=/absolute/path/Q.Sock.Shared.dll`. Для релизного CI передавайте версию из тега через `-p:Version=1.0.0` и используйте то же значение для имени артефакта. Не переименовывайте собственно `AssemblyName` в версионное имя.

## 4. Жизненный цикл и установка

1. Сервер сканирует `Plugins/*.dll` и непосредственные подпапки, загружает сборки через `AssemblyLoadContext`.
2. Находит один публичный конкретный наследник `ServerModule` с конструктором без аргументов; сборки без него игнорируются.
3. Читает `Manifest`, проверяет ID, настройки `Modules:<id>`, `IsConfigured()` и конфликты зарегистрированных ID.
4. Вызывает `ConfigureServices(IServiceCollection, IConfiguration)` до построения контейнера DI. Передаваемая конфигурация уже ограничена секцией `Modules:<id>`.
5. После миграций ядра вызывает `InitializeAsync(IServiceProvider, CancellationToken)` в DI scope. Здесь можно применять миграции плагина.
6. `MapEndpoints(RouteGroupBuilder)` добавляет маршруты под `/api/modules/<id>`. Каталог `GET /api/modules` доступен авторизованным клиентам.

Внешние плагины включены по умолчанию, если `IsConfigured()` возвращает `true`. Пример конфигурации в `instance.json`:

```json
{ "Modules": { "hello": { "Enabled": true } } }
```

Плагин можно отключить через `Enabled: false`. Опциональное свойство `AuthorizationPolicy` ограничивает доступ к каталогу и маршрутам политикой ASP.NET Core (её необходимо зарегистрировать). Конфиденциальные настройки не встраиваются в DLL.

Путь `Plugins:Directory` можно переопределить. При наличии `InstanceConfiguration` относительный путь считается от каталога файла конфигурации, иначе от content root. Для установщиков по умолчанию это `/etc/qsock/Plugins` или `%ProgramData%/Q.Sock/Plugins`.

Остановите сервер, скопируйте DLL, запустите сервер. При обновлении удалите предыдущий файл и положите новый. Не оставляйте две активные DLL одного ID: загрузчик не выбирает максимальную версию, а конфликт зарегистрированных ID приводит к ошибке запуска. Горячая перезагрузка пока не предусмотрена. Удаление DLL не удаляет её данные из SQLite.

## 5. JSON-интерфейс и шаблон формы

Клиент рисует собственные компоненты на основе `ModuleManifest`, `ModuleScreen`, `ModuleScreenData`, `ModuleField`, `ModuleAction`. Сейчас реализовано в веб-клиенте; будущие нативные клиенты должны поддержать тот же контракт. Не передавайте произвольный JavaScript, HTML или XAML.

Виды экранов: `list`, `form`, `member-decorations`, `call-audience`. Расположения: `sidebar`, `settings`, `space`, `chat`, `participants`, `call-audience`, `none`. `AvailabilityUrl` может возвращать `true` или `{ "allowed": true }`; ошибка скрывает элемент, но не заменяет проверку прав на сервере.

Например, добавьте в массив `Screens` из шаблона Hello:

```csharp
new ModuleScreen("preferences", "Настройки", "form",
    "/api/modules/hello/preferences", [],
    Location: "settings")
```

И зарегистрируйте маршруты в `MapEndpoints`:

```csharp
routes.MapGet("/preferences", () => new ModuleScreenData(
    Kind: "form",
    Fields: [new ModuleField("message", "Сообщение", "text", Required: true)],
    Values: new() { ["message"] = "Привет" },
    Actions: [new ModuleAction("save", "Проверить", "POST",
        "/api/modules/hello/preferences")]));

routes.MapPost("/preferences", (HelloPreferences request) =>
{
    if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 100)
        throw new ApiException(400, "Введите сообщение до 100 символов.");
    return new ModuleActionResult("Сообщение принято.");
});
```

Объявите вне класса `public sealed record HelloPreferences(string? Message);`. Этот пример валидирует ввод, но ничего не сохраняет; для сохранения добавьте сервис или БД.

Доступные типы полей: `text`, `email`, `date`, `time`, `datetime-local`, `number`, `select`, `checkbox`, `multiselect`, `links`, `timezone`, `hidden`. Условная видимость: `VisibleWhenField`, `VisibleWhenValue` или `VisibleWhenValues`. Методы действий: `GET`, `POST`, `PUT`, `PATCH`, `DELETE`. Навигация: `screen`, `chat`, `call`, `url` (последние три — GET; для чата/звонка передаётся GUID, для URL — HTTP(S)).

Адреса `DataUrl`, `AvailabilityUrl` и API-действий должны быть в собственном `/api/modules/<id>/`. В URL поддерживаются подстановки `{spaceId}` и `{chatId}`. Не пытайтесь обходить проверку путей или вызывать чужой модуль через его URL в манифесте.

## 6. Патчи встроенного интерфейса

Для вставки кнопки существующий экран можно объявить с `Location: "none"`, чтобы не создать дубликат, а в `Patches` манифеста добавить:

```csharp
new UiPatch(UiTargets.ChatToolbar, "append", ScreenId: "home")
```

| Цель (`UiTargets`) | Операции |
| --- | --- |
| `workspace.sidebar`, `space.toolbar`, `chat.toolbar`, `settings.sections` | `append`, `prepend` |
| `workspace.active-calls`, `chat.new-group`, `chat.details` | `hide`, `update`, `replace` |

`append`, `prepend`, `replace` требуют ID собственного объявленного экрана `list` или `form`. `Title`, `Icon`, `AvailabilityUrl` опциональны. При конфликте патчей встроенного элемента веб-клиент выбирает первый применимый патч в порядке каталога (сервер сортирует модули по ID). Патчи не являются CSS-селекторами и не дают доступ к произвольным элементам клиента. Скрытие кнопки не запрещает соответствующий API.

## 7. Встроенные ресурсы

Предпочтительно поставлять одну DLL: встраивайте SVG, PNG, JSON, локализации, аудио и другие неизменяемые ресурсы через `EmbeddedResource`. Не храните секреты, пользовательские данные или изменяемую конфигурацию в ресурсах.

Чтобы избежать зависимости от автоматически сгенерированного имени ресурса, можно задать точное имя в `.csproj` (добавить `Update` после общего `Include`):

```xml
<EmbeddedResource Update="Resources/logo.svg" LogicalName="hello.logo.svg" />
```

Внутри `MapEndpoints` ресурс можно выдать через обычный авторизованный endpoint:

```csharp
routes.MapGet("/resources/logo.svg", () =>
{
    var stream = typeof(HelloPlugin).Assembly
        .GetManifestResourceStream("hello.logo.svg");
    if (stream is null)
        return Microsoft.AspNetCore.Http.Results.NotFound();
    return Microsoft.AspNetCore.Http.Results.Stream(
        stream, "image/svg+xml");
});
```

Для шаблона создайте `Resources/logo.svg`, например простую статическую иконку без скриптов. `Results.Stream` освобождает поток после отправки. Не принимайте произвольное имя ресурса или путь к файлу от клиента: используйте разрешённый список публичных ресурсов, фиксированные MIME-типы и безопасный контент. Для JSON можно аналогично читать поток и десериализовать DTO в C#. Поле `Icon` в текущем JSON UI обозначает имя встроенной иконки клиента, не URL; автоматическая отрисовка собственных иконок по URL требует расширения UI-контракта.

Универсальная выдача `/api/modules/<id>/resources/...` пока не реализована ядром: приведённый маршрут принадлежит самому плагину. Если нужны сторонние DLL или native-зависимости, которых нет у сервера, поставляйте их в отдельной подпапке плагина с необходимыми метаданными разрешения зависимостей. Встраивание ресурсов само по себе не встраивает исполняемые зависимости.

## 8. Сервисы, данные и безопасность

| Контракт в Shared | Назначение |
| --- | --- |
| `IPluginAccess` | Проверка прав пользователя, чата и пространства |
| `IPluginMessenger` | Уведомления о сообщениях и участниках |
| `IPluginCalls` | Звонки с приглашениями участников |
| `IPluginAuthentication<HttpContext>` | Создание браузерной сессии проверенного пользователя |
| `ISpaceCreationPolicy` | Политика создания пространств |
| `IPluginDatabase` | Соединение с SQLite ядра и контракты строк `Plugin*Row` |
| `ApiException`, `PrincipalExtensions.UserId()` | Ошибки API и ID текущего пользователя |

Внедряйте интерфейсы через DI. Не ссылайтесь на конкретные классы сервера. Для внешней авторизации сначала проверяйте идентичность пользователя и право на вход; `IPluginAuthentication` создаёт сессию и не заменяет проверку подлинности внешней системы. Эндпоинты по умолчанию требуют авторизации; для анонимных интеграционных вызовов нужна собственная проверка подписи, срока и защиты от повторов.

### Шаблон собственного EF Core-контекста

При необходимости используйте `Microsoft.EntityFrameworkCore.Sqlite` совместимой версии. Добавьте в проект `<PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" Version="10.0.16" />`. Пример регистрации внутри `ConfigureServices`:

```csharp
services.AddDbContext<HelloDbContext>((provider, options) =>
    options.UseSqlite(
        provider.GetRequiredService<IPluginDatabase>().Connection,
        sqlite => sqlite.MigrationsHistoryTable("__QsockHelloMigrations")));
```

Добавьте `using Microsoft.EntityFrameworkCore;` и отдельный контекст (не наследуйте `ChatDbContext`):

```csharp
public sealed class HelloDbContext(DbContextOptions<HelloDbContext> options)
    : DbContext(options)
{
    public DbSet<HelloNote> Notes => Set<HelloNote>();

    protected override void OnModelCreating(ModelBuilder builder) =>
        builder.Entity<HelloNote>().ToTable("HelloNotes");
}

public sealed class HelloNote
{
    public Guid Id { get; set; }
    public string Text { get; set; } = "";
}
```

После создания собственных миграций (для `dotnet ef` при необходимости добавьте `Microsoft.EntityFrameworkCore.Design` и `IDesignTimeDbContextFactory<HelloDbContext>`) применяйте их внутри `InitializeAsync`:

```csharp
public override Task InitializeAsync(IServiceProvider services, CancellationToken token) =>
    services.GetRequiredService<HelloDbContext>().Database.MigrateAsync(token);
```

Сервер владеет соединением; не освобождайте его самостоятельно. Используйте отдельную таблицу истории миграций, префикс собственных таблиц и транзакции. Если отображаете таблицы ядра через `Plugin*Row`, исключайте их из миграций (`ToTable(..., t => t.ExcludeFromMigrations())`), согласуйте ключи и не меняйте схему ядра. Не используйте `EnsureCreated()` для общей базы. Перед обновлением сделайте резервную копию БД. Общая SQLite — сознательная связь со схемой сервера, а не полная независимость данных. Moodle сохраняет свою MariaDB и общается с сервером через подписанные HTTPS-запросы.

Плагины работают с правами процесса сервера. `AssemblyLoadContext` не изолирует вредоносный код; устанавливайте только доверенные сборки. Проверяйте права и ввод на каждом изменяющем данные endpoint, а не только на UI. Не записывайте секреты в логи или исходники.

## 9. Релиз и проверка

Рекомендуемый релиз внешнего плагина: тег `v1.0.0`, артефакт `Hello-1.0.0.dll`. В CI выбирайте последний опубликованный Shared-релиз из тегов `shared/v*`, а не глобальный latest, с возможностью указать точный тег. Фиксируйте фактически использованный тег и совместимые версии сервера в описании релиза. Для воспроизводимости предпочтителен явный тег. Не публикуйте Shared повторно вместе с плагином.

Перед публикацией проверьте автономную сборку с готовой Shared DLL без исходников сервера, отсутствие assembly reference на `Q.Sock.Server`, загрузку DLL под версионным именем, отключение плагина и конфликты ID, HTTP/JSON и проверки прав, миграции на чистой и существующей БД. Для JSON UI проверяйте поведение без плагина, добавление и удаление патчей, недоступные контексты и невалидные URL. Интеграционные тесты могут использовать проект сервера как тестовый стенд; это не зависимость поставляемой DLL.

Действующие контракты: [`Q.Sock.Shared/Plugins`](Q.Sock.Shared/Plugins). Загрузчик: [`ServerPluginLoader.cs`](Q.Sock.Server/Modules/ServerPluginLoader.cs). Реализация веб-контракта: [`module-contract.js`](Q.Sock.Server/wwwroot/js/chat/modules/module-contract.js). При изменении API обновляйте это руководство и шаблоны.

## 10. Администрирование (0.3.1)

Переопределите `Metadata`, `Settings` и при необходимости `AdminOnly` в классе ServerModule. Например:

```csharp
public override PluginMetadata Metadata => new("1.0.0", "Author", "Example");
public override PluginSetting[] Settings => [
    new("Token", "Токен", "secret", Required: true),
    new("Limit", "Лимит", "integer", Minimum: 1, Maximum: 100)
];
public override bool AdminOnly => true;
```

Ключи относительны секции Modules:<id>. Поддерживаются text, secret, integer, boolean, select; Enabled управляется ядром. Секреты не возвращаются клиенту; пустое поле секретного значения оставляет его без изменений, сброс удаляет административное переопределение. Не дублируйте секреты в открытых полях, метаданных или результатах собственных endpoint.

Приоритет: обычная конфигурация (appsettings, instance.json, окружение, CLI) затем сохранённые административные переопределения только Modules. Файл state/plugin-settings.protected защищён ASP.NET Data Protection; храните его и каталог keys в резервной копии и ограничьте доступ ОС. Изменения не обновляют DI и маршруты на лету: нужен рестарт. Аудит plugin.settings.request фиксирует действие и ID модуля, не сами значения. Файл и SQLite не образуют общую атомарную транзакцию; при аварии между записью файла и фиксацией БД возможна потеря записи аудита.

AdminOnly защищает группу маршрутов политикой глобального администратора и скрывает каталог от обычных пользователей. Используйте Location = "admin" или UiTargets.Admin (admin.sections) только для таких модулей. Не добавляйте AllowAnonymous к административным маршрутам. Для смешанных плагинов сохраняйте отдельные проверки прав в endpoint.

Проверка Shared требует совпадения major/minor и отсутствия более новой запрошенной версии. Плагины остаются доверенным кодом; отключение не является песочницей. Версия Shared проверяется в метаданных DLL до создания модуля; несовместимые DLL и ошибки чтения показываются в диагностике. Ошибка регистрации DI, инициализации или конфликта ID по-прежнему может остановить запуск сервера.


### Проверка внешней DLL в CI

Linux job собирает отдельный тестовый плагин `tests/browser/plugin-fixture` только против Shared DLL из распакованного релиза и устанавливает его в изолированный каталог, который не входит в релизный архив. Playwright проверяет каталог модулей, административный экран, сохранение настроек, маскирование секретов и запрет доступа обычному пользователю. Второй запуск браузерного стенда с той же тестовой базой проверяет применение настроек после реального перезапуска процесса, затем запрашивает отключение плагина и сброс настроек. Третий запуск проверяет отключённое состояние и отсутствие маршрутов плагина. Отчёты сохраняются раздельно в Actions.

## Медиа в плагинах

Экран с kind `media-gallery` получает от DataUrl массив items. Для каждого элемента задайте kind (`image`, `video` или `audio`), title и url внутри /api/modules/<id>/. Файл запрашивается с авторизацией Q.Sock. Его Content-Type должен совпадать с типом элемента.

```json
{"items":[{"kind":"video","title":"Обзор","url":"/api/modules/example/intro"}]}
```

## Декларативный интерфейс (Shared 0.2.1)

Опишите дерево в `ModuleScreen.Ui` и дополнительные области в `Regions`. Обе структуры используют `Q.Sock.Shared.Plugins.UI.UiNode`. Например, кнопка внизу панели открывает экран текущего модуля.

```cs
new ModuleScreen("courses", "Курсы", "ui", "/api/modules/example/courses", [])
{
    Ui = new("Column", Children: [
        new("Text", Text: "{data.description}"), new("Items"), new("Actions")
    ]),
    Regions = new() {
        ["navigation.footer"] = new("Button", Text: "Курсы", Action: "screen.open")
    }
}
```

Веб-клиент размещает области активных экранов в sidebar, navigation.header, navigation.footer, chat.header, chat.composer, profile, settings, context.user и context.message. Для текущего участника или сообщения доступны {userId} и {messageId} в URL. Для вложенных страниц доступны page.list и page.form.

Контейнеры Row, Column, ScrollView, Stack и Grid принимают Children. List повторяет Children по Items. Привязка целиком занимает строку, например {item.title}, {values.name}, {player.progress}. Действие action.save вызывает разрешённое действие экрана с id save. Выражения и скрипты не выполняются. Нативные клиенты пока поддерживают часть компонентов и GET-переходы.

Экран `ui` со стилем `workspace` в sidebar использует DataUrl вида /api/modules/<id>/library. Клиент отображает каталог в основной панели, разделы в боковой, а плеер сохраняется при переходах. Контракт библиотеки определён в wwwroot/js/chat/media/useLibrary.js. Клиент добавляет к запросу библиотеки `split=1`. Источники `sources` опрашивает устройство пользователя. Для каждого элемента `providers` с полем `name` клиент параллельно запрашивает у плагина `GET /search/{index}?q=...`. Ответ содержит массив треков. Результаты появляются по мере готовности. Если у внешнего трека есть `importKey` из 64 строчных шестнадцатеричных символов, кнопка избранного вызывает `POST /imports/{importKey}`. Плагин сохраняет трек и возвращает его локальные id, title, artist и duration. Клиент не передаёт серверу произвольный URL.

IPluginFiles сохраняет поток под plugins/<id>/<sha256>. Передайте идентификатор модуля и 64 строчных шестнадцатеричных символа SHA-256. Поток должен поддерживать перемотку и находиться в начале. Модуль проверяет права доступа к данным. При копировании экземпляра и резервировании отдельно сохраните каталог plugins в файловом хранилище.
