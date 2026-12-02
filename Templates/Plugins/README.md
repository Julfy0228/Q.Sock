# Разработка плагинов Q.Sock

Для обоих шаблонов нужен .NET SDK 10. Команды выполняются из корня репозитория.

## Серверный модуль

Откройте [ExampleServerModule.cs](Server/ExampleServerModule.cs). Наследуйте класс от `ServerModule` и задайте `Id` и `Version`. Используйте публичный класс с конструктором без параметров. Сервер найдёт его автоматически при запуске.

В `MapEndpoints` регистрируйте HTTP-маршруты, в `ConfigureServices` добавляйте сервисы, а в `Initialize` выполняйте подготовку, которой нужен уже собранный контейнер сервисов. В шаблоне авторизованный `GET /api/modules/example-server/ping` возвращает ID и версию модуля.

```powershell
dotnet build Templates/Plugins/Server -c Release
$env:ServerPlugins__Directory = Join-Path $PWD 'artifacts/example/server-plugins'
New-Item -ItemType Directory -Force $env:ServerPlugins__Directory | Out-Null
Copy-Item Templates/Plugins/Server/bin/Release/net10.0/Example.Server.dll $env:ServerPlugins__Directory
dotnet run --project Q.Sock.Server -- --urls http://127.0.0.1:5210
```

При установке на готовый сервер скопируйте DLL в `server-plugins` рядом с сервером или в каталог из `ServerPlugins:Directory` и перезапустите сервер. Если есть отдельные зависимости, положите их рядом с DLL. В реальном Moodle комплектуются DLL и её `.deps.json`.

## Клиентский плагин

Откройте [ExampleClientPlugin.cs](Client/ExampleClientPlugin.cs). Наследуйте класс от `ClientPlugin` и задайте `Id` и `Version`. Плагин создаёт обычный элемент Avalonia в `CreateView`. Необязательный `GetActions` добавляет действия в меню или панели. `ClientPluginContext` даёт доступ к API выбранного сервера, текущему чату и профилю пользователя.

У класса должен быть публичный конструктор без параметров. Упаковщик читает свойства через экземпляр класса, а клиент строит интерфейс позже, когда вызывает `CreateView` или `GetActions`.

```powershell
dotnet build Templates/Plugins/Client -c Release
$dll = 'Templates/Plugins/Client/bin/Release/net10.0/Example.Client.dll'
$env:ClientPlugins__Directory = Join-Path $PWD 'artifacts/example/client-modules'
$key = Join-Path $PWD 'artifacts/example-publisher/example.pem'
dotnet run --project Tools/ModulePack -c Release -- $dll $env:ClientPlugins__Directory $key
dotnet run --project Q.Sock.Server -- --urls http://127.0.0.1:5210
```

Упаковщик берёт ID, версию и название из класса. При первом запуске он создаёт закрытый ключ в указанном PEM-файле. Храните этот файл отдельно от раздаваемых пакетов и используйте его для следующих выпусков. В `client-modules` попадают DLL и подписанный `manifest.json`. Для готового сервера скопируйте содержимое этого каталога в `ClientPlugins:Directory`.

Подключитесь к серверу из Q.Sock на Windows или Android, подтвердите ключ издателя и нажмите «Пример модуля» в боковой панели. Браузерный клиент получает плагины при сборке приложения. Пример встроенного подключения есть у Moodle в [BrowserApplication.cs](../../Q.Sock.Browser/BrowserApplication.cs).

Для перехода со старых интерфейсов плагинов замените их на базовые классы, пересоберите DLL и заново подпишите клиентский пакет.
