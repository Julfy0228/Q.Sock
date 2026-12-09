using System.Reflection;

namespace Q.Sock.Tests;

/// <summary>
/// Общая логина поиска бинарников проектов в фактической конфигурации сборки.
/// Конфигурация берётся из сгенерированных MSBuild метаданных тестовой сборки
/// (AssemblyMetadata "Configuration" = $(Configuration)), поэтому Release-тесты
/// не подхватывают случайную Debug-сборку. Явный путь через переменные окружения
/// имеет наивысший приоритет.
/// </summary>
internal static class TestBuildEnvironment
{
    /// <summary>Фактическая конфигурация сборки тестовой сборки; null, если метаданных нет.</summary>
    public static string? MetadataConfiguration =>
        Assembly.GetExecutingAssembly()
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "Configuration")
            ?.Value;

    /// <summary>
    /// Путь к DLL проекта с учётом конфигурации: явное окружение, затем
    /// QSOCK_BUILD_CONFIGURATION, затем метаданные сборки. При отсутствии файла —
    /// понятная ошибка со списком проверенных путей вместо молчаливого фолбэка.
    /// </summary>
    public static string RequiredAssembly(string projectPath, string fileName, string? overrideVariable)
    {
        var explicitPath = string.IsNullOrWhiteSpace(overrideVariable)
            ? null
            : Environment.GetEnvironmentVariable(overrideVariable);
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            if (File.Exists(explicitPath))
                return explicitPath;
            throw new FileNotFoundException(
                $"Путь из переменной окружения {overrideVariable} не существует: {explicitPath}"
            );
        }

        var configurations = new List<string>();
        void consider(string? configuration)
        {
            if (!string.IsNullOrWhiteSpace(configuration) && !configurations.Contains(configuration))
                configurations.Add(configuration);
        }
        consider(Environment.GetEnvironmentVariable("QSOCK_BUILD_CONFIGURATION"));
        consider(MetadataConfiguration);
        if (configurations.Count == 0)
        {
            // Метаданные не сгенерированы: запасной порядок без приоритета Debug.
            consider("Debug");
            consider("Release");
        }

        var probed = new List<string>();
        foreach (var configuration in configurations)
        {
            var candidate = Path.Combine(
                RepositoryRoot(), projectPath, "bin", configuration, "net10.0", fileName
            );
            probed.Add(candidate);
            if (File.Exists(candidate))
                return candidate;
        }
        throw new FileNotFoundException(
            $"Не найдена сборка {fileName} проекта {projectPath}. Проверенные пути: "
            + string.Join("; ", probed)
            + ". Соберите проекты в той же конфигурации, что и тесты "
            + "(dotnet build -c <конфигурация>) или задайте путь переменной окружения."
        );
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Q.Sock.slnx")))
            directory = directory.Parent;
        return directory?.FullName
            ?? throw new InvalidOperationException(
                "Не найден корень репозитория Q.Sock (Q.Sock.slnx) от каталога " + AppContext.BaseDirectory
            );
    }
}
