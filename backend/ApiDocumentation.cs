using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using System.Text.Json.Nodes;

namespace MeetFlow.Api;

public static class ApiDocumentation
{
    public static void Configure(OpenApiOptions options) => options.AddDocumentTransformer((doc, _, _) =>
    {
        doc.Info = new OpenApiInfo {
            Title = "MeetFlow API", Version = "v1",
            Description = """
                Test the meeting-notes API here without writing code.

                **Start here:** Open POST /api/auth/login and send the example demo credentials.
                Copy `token` from the response, open the authentication control, select Bearer,
                and paste just the token (without the word Bearer). Protected requests will add
                the Authorization header automatically. Tokens expire after two hours.

                Create a meeting using pasted text or a TXT/VTT/MD file. Creation returns 201
                as soon as the transcript is saved. GET the meeting again to watch
                analysisStatus change from pending to processing, then done or failed.
                A failed AI run does not delete the transcript; POST /analyze queues a retry.
                Free OpenRouter models may be rate limited, unavailable or slow.

                Seed accounts: demo@meetflow.test and other@meetflow.test, both with
                password Password123. Use the second account to verify isolation: an ID
                owned by the first account returns 404. Example request data is fictional.
                Deleting an account soft-deletes it and invalidates its existing tokens.
                Register a disposable account for this test; do not delete the demo accounts.
                """
        };
        doc.Components ??= new();
        doc.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        doc.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme {
            Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT",
            Description = "Paste the token returned by register/login. Do not include the word Bearer."
        };
        var schemas = doc.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
        OpenApiSchemaReference Ref(string name) => new(name, doc);
        schemas["AccountUser"] = Obj(("id", Integer()), ("email", Text()), ("name", Text()));
        schemas["AuthSession"] = Obj(("token", Text()), ("user", Ref("AccountUser")));
        schemas["ActionItemResponse"] = Obj(("id", Integer()), ("meetingId", Integer()), ("meetingTitle", Text()),
            ("description", Text()), ("owner", NullableText()), ("dueDate", NullableText("date")),
            ("status", new OpenApiSchema { Type = JsonSchemaType.String, Enum = [JsonValue.Create("todo"), JsonValue.Create("in progress"), JsonValue.Create("done")] }),
            ("completed", new OpenApiSchema { Type = JsonSchemaType.Boolean }),
            ("sourceQuote", NullableText()));
        schemas["MeetingListItem"] = Obj(("id", Integer()), ("title", Text()), ("meetingDate", Text("date")),
            ("analysisStatus", Text()), ("createdAt", Text("date-time")), ("actionCount", Integer()), ("openActionCount", Integer()));
        schemas["MeetingDetails"] = Obj(("id", Integer()), ("title", Text()), ("meetingDate", Text("date")),
            ("transcript", Text()), ("summary", Text()), ("decisions", Array(Text())),
            ("analysisStatus", new OpenApiSchema { Type = JsonSchemaType.String,
                Enum = [JsonValue.Create("pending"), JsonValue.Create("processing"), JsonValue.Create("done"), JsonValue.Create("failed")] }),
            ("analysisError", NullableText()), ("actions", Array(Ref("ActionItemResponse"))));
        schemas["ValidationErrors"] = Obj(("errors", new OpenApiSchema { Type = JsonSchemaType.Object, AdditionalProperties = Text() }));

        foreach (var (path, item) in doc.Paths)
        foreach (var (method, operation) in item.Operations ?? [])
        {
            var route = path.TrimEnd('/');
            var key = $"{method.ToString().ToUpperInvariant()} {route}";
            var anonymous = route is "/api/auth/register" or "/api/auth/login";
            operation.Security = anonymous ? [] : [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", doc)] = [] }];
            operation.Responses ??= new();
            operation.Responses["400"] = Response("Invalid input. Field messages are returned in errors.", Ref("ValidationErrors"));
            if (!anonymous) operation.Responses["401"] = Response("Missing/expired token, or the account was deleted.");
            if (route.Contains("{id}")) operation.Responses["404"] = Response("Not found, or owned by another user.");
            if (anonymous || route == "/api/account") operation.Responses["429"] = Response("Too many authentication attempts. Wait before retrying.");

            var entry = Describe(key);
            operation.Summary = entry.Summary;
            operation.Description = entry.Description;
            operation.Responses.Remove("200");
            IOpenApiSchema? responseSchema = key switch {
                "POST /api/auth/register" or "POST /api/auth/login" => Ref("AuthSession"),
                "GET /api/me" => Ref("AccountUser"),
                "GET /api/meetings" => Array(Ref("MeetingListItem")),
                "GET /api/actions" => Array(Ref("ActionItemResponse")),
                "POST /api/meetings/{id}/actions" or "PUT /api/actions/{id}" => Ref("ActionItemResponse"),
                _ when method.ToString().Equals("DELETE", StringComparison.OrdinalIgnoreCase) => null,
                _ => Ref("MeetingDetails")
            };
            operation.Responses[entry.Code] = Response(entry.Summary, responseSchema);
            if (key == "POST /api/auth/login") operation.Responses["401"] = Response("Invalid email/password, or the account was deleted.", Ref("ValidationErrors"));
            if (key == "POST /api/auth/register") operation.Responses["409"] = Response("Email is already registered, including a soft-deleted account.", Ref("ValidationErrors"));
            if (key == "POST /api/meetings/upload")
                operation.RequestBody = new OpenApiRequestBody { Required = true, Content = new Dictionary<string, OpenApiMediaType> {
                    ["multipart/form-data"] = new() { Schema = new OpenApiSchema {
                        Type = JsonSchemaType.Object, Required = new HashSet<string> { "file" },
                        Properties = new Dictionary<string, IOpenApiSchema> {
                            ["file"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary", Description = "TXT, VTT or MD. Maximum 1,000,000 bytes and 200,000 transcript characters." },
                            ["title"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "Up to 200 characters; defaults to the filename when omitted." },
                            ["date"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "date", Description = "YYYY-MM-DD; defaults to today's UTC date when omitted." }
                        }
                    } }
                } };
            if (Example(key) is { } example && operation.RequestBody?.Content?.TryGetValue("application/json", out var media) == true && media is not null)
                media.Example = JsonNode.Parse(example);
        }
        return Task.CompletedTask;
    });

    static OpenApiSchema Text(string? format = null) => new() { Type = JsonSchemaType.String, Format = format };
    static OpenApiSchema NullableText(string? format = null) => new() { Type = JsonSchemaType.String | JsonSchemaType.Null, Format = format };
    static OpenApiSchema Integer() => new() { Type = JsonSchemaType.Integer, Format = "int32" };
    static OpenApiSchema Array(IOpenApiSchema items) => new() { Type = JsonSchemaType.Array, Items = items };
    static OpenApiSchema Obj(params (string Name, IOpenApiSchema Schema)[] fields) => new() {
        Type = JsonSchemaType.Object, Properties = fields.ToDictionary(x => x.Name, x => x.Schema)
    };
    static OpenApiResponse Response(string description, IOpenApiSchema? schema = null) => new() {
        Description = description, Content = schema is null ? null : new Dictionary<string, OpenApiMediaType> {
            ["application/json"] = new() { Schema = schema }
        }
    };

    static (string Summary, string Description, string Code) Describe(string key) => key switch {
        "POST /api/auth/register" => ("Register an account", "Name: 1–100 characters. Valid email up to 254 characters. Password: 8–72 characters with a letter and number. Returns a JWT and signs the new account in.", "201"),
        "POST /api/auth/login" => ("Sign in", "Use a seed account or your registered account. Wrong credentials and deleted accounts return 401.", "200"),
        "GET /api/me" => ("Get your account", "Returns only the signed-in user's basic profile.", "200"),
        "DELETE /api/account" => ("Soft-delete your account", "Requires your current password. Retains the database row, blocks future sign-ins and rejects existing JWTs. Use a disposable account for this test.", "204"),
        "GET /api/meetings" => ("List your meetings", "Returns only your meetings, newest meeting date first, with action counts and analysis status.", "200"),
        "POST /api/meetings" => ("Save a pasted transcript", "Required: title (1–200 characters), date (YYYY-MM-DD), transcript (1–200,000 characters). Returns immediately; poll the detail route for AI results.", "201"),
        "POST /api/meetings/upload" => ("Upload a transcript file", "Send multipart/form-data with file, title and date. Supports .txt, .vtt and .md. The saved transcript survives AI failure.", "201"),
        "GET /api/meetings/{id}" => ("Get a meeting and its notes", "Includes the original transcript, summary, decisions, actions and AI progress/error. Other users' IDs return 404.", "200"),
        "PUT /api/meetings/{id}" => ("Edit meeting notes", "Send any of title, date, summary (up to 5,000 characters), decisions (up to 50 strings of 1,000 characters). Omitted fields stay unchanged; [] clears decisions.", "200"),
        "DELETE /api/meetings/{id}" => ("Delete a meeting", "Permanently deletes your meeting and its action items. This is separate from account soft deletion.", "204"),
        "POST /api/meetings/{id}/analyze" => ("Queue or retry AI analysis", "Returns 202 immediately. An existing pending/processing job is reused. Poll GET meeting detail. Existing actions are kept; suggestions matching an existing description, owner and due date are skipped.", "202"),
        "POST /api/meetings/{id}/actions" => ("Add an action item", "Description required (1–500 characters). Owner up to 100 characters; dueDate YYYY-MM-DD or blank. Status: todo, in progress, done; defaults to todo.", "201"),
        "PUT /api/actions/{id}" => ("Edit or complete an action item", "Send only changed fields: description, owner, dueDate, status. Empty owner/dueDate clears that value. Set status to done to tick off the task. Edited items are kept on AI reruns.", "200"),
        "DELETE /api/actions/{id}" => ("Delete an action item", "Deletes an action belonging to you. Other users' IDs return 404.", "204"),
        "GET /api/actions" => ("List your action items across meetings", "No status parameter means open tasks (todo + in progress). status: todo, in progress, done or all. owner: case-insensitive partial match. overdue=true excludes completed tasks. meetingId optionally limits the meeting.", "200"),
        _ => (key, "", "200")
    };

    static string? Example(string key) => key switch {
        "POST /api/auth/login" => """{"email":"demo@meetflow.test","password":"Password123"}""",
        "POST /api/auth/register" => """{"name":"Review User","email":"review@example.test","password":"ReviewPass123"}""",
        "DELETE /api/account" => """{"password":"ReviewPass123"}""",
        "POST /api/meetings" => """{"title":"Example planning meeting","date":"2026-12-03","transcript":"Sam: We agreed to launch on Friday. I will send the launch checklist by 4 December 2026."}""",
        "PUT /api/meetings/{id}" => """{"summary":"Reviewed summary.","decisions":["Launch on Friday."]}""",
        "POST /api/meetings/{id}/actions" => """{"description":"Send launch checklist","owner":"Sam","dueDate":"2026-12-04","status":"todo"}""",
        "PUT /api/actions/{id}" => """{"status":"done"}""",
        _ => null
    };
}
