using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Q.Sock.Shared.Plugins;

namespace Q.Sock.Server.Modules.Moodle;

public sealed partial class MoodleModule
{
    private const string Api = "/api/modules/moodle";
    private const string SpaceApi = Api + "/spaces/{spaceId}";
    private const string ChatApi = Api + "/chats/{chatId}";
    private static readonly string[] GroupColors =
        ["#77b6ed", "#d49aeb", "#6ac9ac", "#e2a577", "#e78eac", "#a4afea", "#acd57c", "#e58985"];

    static partial void AddCourseFeatures(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<MoodleFeatureService>();
        services.AddScoped<ISpaceCreationPolicy, MoodleSpaceCreationPolicy>();
        services.AddHostedService<MoodleReminderService>();
    }

    static partial void AddCourseScreens(List<ModuleScreen> screens) => screens.AddRange(
    [
        new("courses", "Учебные курсы", "list", Api + "/courses", [],
            Icon: "SchoolOutlined", AvailabilityUrl: Api + "/courses/available"),
        new("space-lessons", "Занятия курса", "list", SpaceApi + "/lessons", [],
            "space", "EventOutlined", SpaceApi + "/available"),
        new("chat-lessons", "Занятия курса", "list", ChatApi + "/lessons", [],
            "chat", "EventOutlined", ChatApi + "/available"),
        new("plan", "Запланировать занятие", "form", SpaceApi + "/plan", [],
            "space", "EventAvailableOutlined", SpaceApi + "/can-plan"),
        new("chat-plan", "Запланировать занятие", "form", SpaceApi + "/plan", [],
            "chat", "EventAvailableOutlined", SpaceApi + "/can-plan"),
        new("subgroups", "Подгруппы", "list", SpaceApi + "/subgroups", [],
            "space", "GroupsOutlined", SpaceApi + "/manage"),
        new("chat-subgroups", "Подгруппы", "list", SpaceApi + "/subgroups", [],
            "chat", "GroupsOutlined", SpaceApi + "/manage"),
        new("member-groups", "Учебные группы", "member-decorations", SpaceApi + "/members", [],
            "participants", "GroupsOutlined", SpaceApi + "/available"),
        new("audience", "Кому позвонить", "call-audience", ChatApi + "/audience", [],
            "call-audience", "CallOutlined", ChatApi + "/can-call"),
        new("policy", "Права студентов", "form", Api + "/policy", [],
            "settings", "SchoolOutlined", Api + "/policy/available"),
    ]);

    static partial void MapCourseFeatures(RouteGroupBuilder routes)
    {
        routes.MapGet("/courses", Courses);
        routes.MapGet("/courses/available", async (HttpContext context, MoodleFeatureService features,
            CancellationToken token) => (await features.Courses(context.User.UserId(), token)).Length > 0);

        var space = routes.MapGroup("/spaces/{spaceId:guid}");
        space.MapGet("/available", (Guid spaceId, HttpContext context, MoodleFeatureService features,
            CancellationToken token) => features.IsCourse(spaceId, context.User.UserId(), token));
        space.MapGet("/manage", (Guid spaceId, HttpContext context, MoodleFeatureService features,
            CancellationToken token) => features.CanManage(spaceId, context.User.UserId(), token));
        space.MapGet("/can-plan", CanPlan);
        space.MapGet("/rooms", Rooms);
        space.MapGet("/lessons", SpaceLessons);
        space.MapGet("/plan", PlanForm);
        space.MapPost("/plan", async (Guid spaceId, MoodleLessonRequest request, HttpContext context,
            MoodleFeatureService features, CancellationToken token) =>
        {
            var count = await features.Plan(spaceId, context.User.UserId(), request, token);
            return new ModuleActionResult(count == 1 ? "Занятие запланировано." : $"Запланировано занятий: {count}.");
        });
        space.MapGet("/members", Members);
        space.MapGet("/subgroups", Subgroups);
        space.MapGet("/subgroups/{groupId}", SubgroupForm);
        space.MapPut("/subgroup", async (Guid spaceId, MoodleSubgroupRequest request, HttpContext context,
            MoodleFeatureService features, CancellationToken token) =>
        {
            await features.Assign(spaceId, context.User.UserId(), request, token);
            return new ModuleActionResult("Подгруппы обновлены.");
        });

        var chat = routes.MapGroup("/chats/{chatId:guid}");
        chat.MapGet("/available", async (Guid chatId, HttpContext context, MoodleFeatureService features,
            CancellationToken token) => await features.IsCourse(await features.SpaceForChat(chatId, token),
            context.User.UserId(), token));
        chat.MapGet("/lessons", ChatLessons);
        chat.MapGet("/can-call", CanCall);
        chat.MapGet("/audience", Audience);
        chat.MapPost("/calls", async (Guid chatId, MoodleAudienceRequest request, HttpContext context,
            MoodleFeatureService features, IPluginCalls calls, CancellationToken token) =>
        {
            var user = context.User.UserId();
            var spaceId = await ChatSpace(chatId, features, token);
            var recipients = await features.Recipients(spaceId, chatId, user, request, token);
            var call = await calls.StartWithRoomInvitations(user, chatId, recipients);
            return new ModuleActionResult(CallId: call.Id);
        });

        routes.MapGet("/policy/available", async (HttpContext context, IPluginAccess access) =>
            await access.IsAdmin(context.User.UserId()));
        routes.MapGet("/policy", PolicyForm);
        routes.MapPut("/policy", async (MoodlePolicyRequest request, HttpContext context, MoodleFeatureService features,
            CancellationToken token) =>
        {
            await features.SetPolicy(context.User.UserId(), request.AllowSpaceCreation, token);
            return new ModuleActionResult("Настройки сохранены.");
        });

        routes.MapPost("/calendar", async (HttpRequest request, MoodleRequests signed, MoodleFeatureService features,
            CancellationToken token) => Results.Ok(await features.Calendar(
                await signed.Read<MoodleCalendarRequest>(request, token), token))).AllowAnonymous();
    }

    private static async Task<ModuleScreenData> Courses(HttpContext context, MoodleFeatureService features,
        CancellationToken token)
    {
        var records = await features.Courses(context.User.UserId(), token);
        return new(Items: records.Select(course => new ModuleListItem(course.Title, null,
        [
            Screen("rooms", "Комнаты и обсуждения", $"{Api}/spaces/{course.SpaceId:D}/rooms"),
            Screen("lessons", "Занятия", $"{Api}/spaces/{course.SpaceId:D}/lessons"),
        ])).ToArray());
    }

    private static async Task<ModuleScreenData> Rooms(Guid spaceId, HttpContext context, MoodleFeatureService features,
        CancellationToken token)
    {
        var user = context.User.UserId();
        var course = await features.Course(spaceId, user, token);
        var rooms = await features.Rooms(course, user, token);
        var actions = await features.CanManage(spaceId, user, token) && rooms.Any()
            ? new[] { Screen("plan", "Запланировать занятие", $"{Api}/spaces/{spaceId:D}/plan") } : [];
        return new(Title: "Комнаты курса", Kind: "list", Items: rooms.Select(room =>
        {
            var links = new List<ModuleAction> { OpenChat("room", "Открыть комнату", room.RoomId) };
            if (room.DiscussionId is Guid discussion)
                links.Add(OpenChat("discussion", "Открыть обсуждение", discussion));
            return new ModuleListItem(room.Title, null, links.ToArray());
        }).ToArray(), Actions: actions);
    }

    private static async Task<ModuleScreenData> SpaceLessons(Guid spaceId, HttpContext context,
        MoodleFeatureService features, CancellationToken token)
    {
        var user = context.User.UserId();
        var course = await features.Course(spaceId, user, token);
        var lessons = await features.Lessons(course, user, token);
        return new(Title: "Занятия курса", Kind: "list", Items: lessons.Select(lesson =>
        {
            var links = new List<ModuleAction> { OpenChat("room", "Открыть комнату", lesson.RoomId) };
            links.AddRange((JsonSerializer.Deserialize<string[]>(lesson.Materials) ?? [])
                .Select((link, index) => new ModuleAction($"material-{index}", $"Материал {index + 1}", "GET", link, "url")));
            return new ModuleListItem(lesson.Title, lesson.ContactEmail, links.ToArray(),
                DateTime.SpecifyKind(lesson.StartsAtUtc, DateTimeKind.Utc), lesson.DurationMinutes);
        }).ToArray());
    }

    private static async Task<ModuleScreenData> ChatLessons(Guid chatId, HttpContext context,
        MoodleFeatureService features, IPluginAccess access, CancellationToken token)
    {
        await access.RequireChat(chatId, context.User.UserId());
        return await SpaceLessons(await ChatSpace(chatId, features, token), context, features, token);
    }

    private static async Task<bool> CanPlan(Guid spaceId, HttpContext context, MoodleFeatureService features,
        CancellationToken token)
    {
        var user = context.User.UserId();
        return await features.CanManage(spaceId, user, token) && await features.HasRoom(spaceId, null, user, token);
    }

    private static async Task<ModuleScreenData> PlanForm(Guid spaceId, HttpContext context,
        MoodleFeatureService features, IPluginAccess access, TimeProvider clock, CancellationToken token)
    {
        var user = context.User.UserId();
        var course = await features.Course(spaceId, user, token);
        await access.RequireSpaceManagement(spaceId, user);
        var rooms = await features.Rooms(course, user, token);
        string[] repeating = ["numerator", "denominator"];
        return new(Title: "Запланировать занятие", Kind: "form",
            Fields:
            [
                new("title", "Название занятия", "text", true, Placeholder: "Введите название занятия"),
                new("activityId", "Голосовая комната", "select", true,
                    rooms.Select(room => new ModuleOption(room.RoomId.ToString("D"), room.Title)).ToArray()),
                new("date", "Дата", "date", true),
                new("time", "Начало", "time", true),
                new("timezone", "", "timezone"),
                new("minutes", "Длительность, мин", "number", true),
                new("repeat", "Повтор", "select", true,
                    [new("none", "Без повторов"), new("numerator", "По числителю"), new("denominator", "По знаменателю")]),
                new("firstNumerator", "Дата в первой неделе числителя", "date", true,
                    VisibleWhenField: "repeat", VisibleWhenValues: repeating),
                new("repeatUntil", "Повторять до", "date", true,
                    VisibleWhenField: "repeat", VisibleWhenValues: repeating),
                new("contactEmail", "Почта для связи", "email", Placeholder: "name@example.org"),
                new("reminder", "Напомнить участникам", "checkbox"),
                new("materials", "Ссылки на материалы", "links", Placeholder: "https://"),
            ],
            Values: new()
            {
                ["activityId"] = rooms.FirstOrDefault()?.RoomId.ToString("D"),
                ["date"] = clock.GetUtcNow().AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                ["time"] = "10:00", ["minutes"] = 90, ["repeat"] = "none", ["reminder"] = true,
            },
            Actions: [new("save", "Запланировать", "POST", $"{Api}/spaces/{spaceId:D}/plan")]);
    }

    private static async Task<ModuleScreenData> Members(Guid spaceId, HttpContext context, MoodleFeatureService features,
        CancellationToken token)
    {
        var user = context.User.UserId();
        var groups = await features.Groups(spaceId, user, token);
        var roles = await features.Roles(spaceId, user, token);
        var tags = groups.GroupBy(row => row.GroupId).Select((rows, index) => new
        {
            ids = rows,
            tag = new ModuleMemberRole(rows.First().GroupName, rows.First().GroupName,
                GroupColors[index % GroupColors.Length], int.MaxValue - index),
        }).SelectMany(group => group.ids.Select(row => new { row, group.tag })).ToLookup(item => item.row.UserId);
        return new(Kind: "member-decorations", Description: "Состав и учебные группы обновляются из Moodle.",
            Decorations: roles.Select(role => new ModuleMemberDecoration(role.UserId,
                tags[role.UserId].SelectMany(item => item.row.Subgroup is int subgroup
                    ? new[] { item.tag, new ModuleMemberRole($"{item.row.GroupName} · {subgroup}-я подгруппа", null, null) }
                    : [item.tag]).ToArray(),
                role.Role == "moderator" ? "Преподаватель" : "Студент")).ToArray());
    }

    private static async Task<ModuleScreenData> Subgroups(Guid spaceId, HttpContext context,
        MoodleFeatureService features, IPluginAccess access, CancellationToken token)
    {
        var user = context.User.UserId();
        await access.RequireSpaceManagement(spaceId, user);
        var rows = await features.Groups(spaceId, user, token);
        return new(Title: "Подгруппы курса", Kind: "list",
            Items: rows.Where(row => row.Role == "member").GroupBy(row => (row.GroupId, row.GroupName))
                .Select(group => new ModuleListItem(group.Key.GroupName, $"{group.Count()} чел.",
                    [Screen("assign", "Назначить подгруппы", $"{Api}/spaces/{spaceId:D}/subgroups/{group.Key.GroupId}")]))
                .ToArray());
    }

    private static async Task<ModuleScreenData> SubgroupForm(Guid spaceId, string groupId, HttpContext context,
        MoodleFeatureService features, IPluginAccess access, CancellationToken token)
    {
        var user = context.User.UserId();
        await access.RequireSpaceManagement(spaceId, user);
        var rows = (await features.Groups(spaceId, user, token))
            .Where(row => row.GroupId == groupId && row.Role == "member").ToArray();
        if (rows.Length == 0)
            throw new ApiException(404, "Учебная группа недоступна.");
        return new(Title: rows[0].GroupName, Kind: "form",
            Fields:
            [
                new("groupId", "", "hidden", true),
                new("userIds", "Студенты", "multiselect", true, rows.Select(row =>
                    new ModuleOption(row.UserId.ToString("D"), row.Subgroup is int subgroup
                        ? $"{row.Name} · {subgroup}-я подгруппа" : row.Name)).ToArray()),
                new("subgroup", "Подгруппа", "select", true,
                    [new("none", "Без подгруппы"), new("1", "1-я подгруппа"), new("2", "2-я подгруппа")]),
            ],
            Values: new() { ["groupId"] = groupId, ["subgroup"] = "1" },
            Actions: [new("save", "Назначить выбранным", "PUT", $"{Api}/spaces/{spaceId:D}/subgroup")]);
    }

    private static async Task<bool> CanCall(Guid chatId, HttpContext context, MoodleFeatureService features,
        CancellationToken token)
    {
        var user = context.User.UserId();
        var spaceId = await features.SpaceForChat(chatId, token);
        return spaceId is Guid id && await features.CanManage(id, user, token) &&
            await features.HasRoom(id, chatId, user, token);
    }

    private static async Task<ModuleScreenData> Audience(Guid chatId, HttpContext context,
        MoodleFeatureService features, CancellationToken token)
    {
        var roster = await features.RoomAudience(await ChatSpace(chatId, features, token), chatId, context.User.UserId(), token);
        return new(Title: "Кому позвонить", Kind: "call-audience",
            Groups: MoodleFeatureService.AudienceGroups(roster).Select(group => new ModuleAudienceGroup(
                group.Id, group.Title, group.Members.Select(row => new ModuleAudienceMember(row.UserId, row.Name)).ToArray()))
                .ToArray(),
            Actions: [new("call", "Позвонить", "POST", $"{Api}/chats/{chatId:D}/calls")]);
    }

    private static async Task<ModuleScreenData> PolicyForm(HttpContext context, MoodleFeatureService features,
        IPluginAccess access, CancellationToken token)
    {
        await access.RequireAdmin(context.User.UserId());
        return new(Title: "Права студентов", Kind: "form",
            Fields: [new("allowSpaceCreation", "Студенты могут создавать свои пространства", "checkbox")],
            Values: new() { ["allowSpaceCreation"] = await features.GetPolicy(token) },
            Actions: [new("save", "Сохранить", "PUT", Api + "/policy")]);
    }

    private static async Task<Guid> ChatSpace(Guid chatId, MoodleFeatureService features, CancellationToken token) =>
        await features.SpaceForChat(chatId, token) ?? throw new ApiException(404, "Учебная комната недоступна.");

    private static ModuleAction Screen(string id, string label, string url) => new(id, label, "GET", url, "screen");
    private static ModuleAction OpenChat(string id, string label, Guid chatId) =>
        new(id, label, "GET", chatId.ToString("D"), "chat");
}
