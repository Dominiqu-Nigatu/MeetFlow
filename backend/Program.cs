using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using MeetFlow.Api;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Scalar.AspNetCore;
using static MeetFlow.Api.Claims;

var builder = WebApplication.CreateBuilder(args);

//reads settings from local env. but then it doenst replace values that are already filled
//in within the apps configuration
if (File.Exists(".env"))
    foreach (var line in File.ReadAllLines(".env"))
    {
        var t = line.Trim();
        if (t.Length == 0 || t.StartsWith('#') || !t.Contains('=')) continue;
        var i = t.IndexOf('=');
        var k = t[..i].Trim();
        if (Environment.GetEnvironmentVariable(k) is null)
            Environment.SetEnvironmentVariable(k, t[(i + 1)..].Trim().Trim('"'));
    }
builder.Configuration.AddEnvironmentVariables();

//makes secret key app uses to keep users signed in
//if in developement and theres no key then it makes a temp one
//if outside of development and theres no key then it stops
//the temp key changes when app restarts, so users need to log in again
var cfg = builder.Configuration;
var jwtSecret = cfg["JWT_SECRET"];
if (string.IsNullOrWhiteSpace(jwtSecret) || jwtSecret.Length < 32)
{
    if (!builder.Environment.IsDevelopment()) throw new Exception("JWT_SECRET (32+ chars) is required.");
    jwtSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    Console.WriteLine("WARNING: JWT_SECRET not set, using a random one for this run.");
}
var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret));

//connects the db
//sets up bacground ai analysis and api docs
//and formats api data as json
builder.Services.AddDbContext<AppDb>(o => o.UseSqlite(cfg["DB_CONNECTION"] ?? "Data Source=meetflow.db"));
builder.Services.AddHttpClient<AiService>(c => c.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddHostedService<AnalysisWorker>();
builder.Services.AddOpenApi(ApiDocumentation.Configure);
builder.Services.Configure<JsonOptions>(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
//lets frontend make requests to the backend
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins((cfg["CORS_ORIGINS"] ?? "http://localhost:4200").Split(',')).AllowAnyHeader().AllowAnyMethod()));


//limits login and reg attempts to 20 per IP address.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
});


//checks login tokens are made by the app and arent expired and are still valid.
//and checks the user still exists and is not soft-deleted.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = "meetflow", ValidAudience = "meetflow", IssuerSigningKey = signingKey,
        ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true,
        ValidateIssuerSigningKey = true, ClockSkew = TimeSpan.FromSeconds(30),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256]
    };
    o.MapInboundClaims = false;
    o.Events = new JwtBearerEvents
    {
        OnTokenValidated = async ctx =>
        {
            var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDb>();
            var id = int.Parse(ctx.Principal!.FindFirstValue("sub")!);
            if (!await db.Users.AnyAsync(u => u.Id == id && u.DeletedAt == null)) ctx.Fail("User no longer exists.");
        }
    };
});
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser().Build());


//builds the app
var app = builder.Build();

//creates the db tables if missing, then adds the two demo users if they arent already there
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    db.Database.EnsureCreated();
    var actionItemColumns = await db.Database
        .SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('ActionItems')")
        .ToListAsync();

    foreach (var (email, name) in new[] { ("demo@meetflow.test", "Demo User"), ("other@meetflow.test", "Other User") })
        if (!db.Users.IgnoreQueryFilters().Any(u => u.Email == email))
            db.Users.Add(new User { Email = email, Name = name, PasswordHash = BCrypt.Net.BCrypt.HashPassword("Password123") });
    db.SaveChanges();
}

app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi().AllowAnonymous();
app.MapScalarApiReference(o => o.WithTitle("MeetFlow API").AddPreferredSecuritySchemes("Bearer")
    .HideModels().HideClientButton()).AllowAnonymous();

//creates signed pass expiring in 2hrs
string Token(User u)
{
    var jwt = new System.IdentityModel.Tokens.Jwt.JwtSecurityToken("meetflow", "meetflow",
        [new Claim("sub", u.Id.ToString())], expires: DateTime.UtcNow.AddHours(2),
        signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));
    return new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(jwt);
}   //authdto sends the pass and users details back to the frontend
object AuthDto(User u) => new { token = Token(u), user = new { u.Id, u.Email, u.Name } };


var auth = app.MapGroup("/api/auth").AllowAnonymous().RequireRateLimiting("auth");

//the registration endpoint
//checks email is valid and not already registered
//hashes the password and saves the new user
auth.MapPost("/register", async (RegisterReq r, AppDb db) =>
{
    if (V.Check(("email", V.Email(r.Email)), ("name", V.Name(r.Name)), ("password", V.NewPassword(r.Password))) is { } bad) return bad;
    var email = r.Email!.Trim().ToLowerInvariant();
    if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == email))
        return Results.Conflict(new { errors = new { email = "That email is already registered." } });
    var user = new User { Email = email, Name = r.Name!.Trim(), PasswordHash = BCrypt.Net.BCrypt.HashPassword(r.Password) };
    db.Users.Add(user);
    await db.SaveChangesAsync();
    return Results.Created($"/api/me", AuthDto(user));
});

//login endpoint
//checks the details, finds the acc and checks password
var dummyHash = BCrypt.Net.BCrypt.HashPassword("dummy-password-1");
auth.MapPost("/login", async (LoginReq r, AppDb db) =>
{
    if (V.Check(("email", V.Email(r.Email)), ("password", string.IsNullOrEmpty(r.Password) ? "Password is required." : null)) is { } bad) return bad;
    var email = r.Email!.Trim().ToLowerInvariant();
    var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email && u.DeletedAt == null);
    var ok = BCrypt.Net.BCrypt.Verify(r.Password, user?.PasswordHash ?? dummyHash);
    return user is null || !ok ? Results.Json(new { errors = new { form = "Invalid email or password." } }, statusCode: 401)  : Results.Ok(AuthDto(user));
}); //and also shows the same error all the time. for security purposes, so people cant guess an email is registered or not.

//gets the users details to show in frontend
app.MapGet("/api/me", async (ClaimsPrincipal p, AppDb db) => await db.Users.Where(u => u.Id == Uid(p)).Select(u => new { u.Id, u.Email, u.Name }).FirstAsync());

//checks password, then marks as deleted
app.MapDelete("/api/account", async ([Microsoft.AspNetCore.Mvc.FromBody] DeleteAccountReq r, ClaimsPrincipal p, AppDb db) =>
{
    if (V.Check(("password", string.IsNullOrEmpty(r.Password) ? "Password is required." : null)) is { } bad) return bad;
    var user = await db.Users.FirstAsync(u => u.Id == Uid(p));
    if (!BCrypt.Net.BCrypt.Verify(r.Password, user.PasswordHash))
        return Results.BadRequest(new { errors = new { password = "Password is incorrect." } });
    user.DeletedAt = DateTime.UtcNow;
    await db.SaveChangesAsync();
    return Results.NoContent();
}).RequireRateLimiting("auth");



var meetings = app.MapGroup("/api/meetings");

//gets the users meetings
meetings.MapGet("/", async (ClaimsPrincipal p, AppDb db) =>
    (await db.Meetings.Include(m => m.Actions).Where(m => m.UserId == Uid(p))
        .OrderByDescending(m => m.MeetingDate).ThenByDescending(m => m.Id).ToListAsync())
    .Select(m => m.ToListDto()));

//gets specific meeting
meetings.MapGet("/{id:int}", async (int id, ClaimsPrincipal p, AppDb db) =>
    await Owned(db, p, id) is { } m ? Results.Ok(m.ToDetailDto()) : Results.NotFound());

//create a meeting  with submitted text. checks title date and transcript
meetings.MapPost("/", async (MeetingReq r, ClaimsPrincipal p, AppDb db) =>
{
    if (V.Check(("title", V.Title(r.Title)), ("date", V.Date(r.Date)), ("transcript", V.Transcript(r.Transcript))) is { } bad) return bad;
    var m = await CreateMeeting(db, Uid(p), r.Title!, r.Date!, r.Transcript!);
    return Results.Created($"/api/meetings/{m.Id}", m.ToDetailDto());
});

//deals with transcript file uploads. txt, vtt and md that are 1mb 
//checks title, date and transcript
meetings.MapPost("/upload", async (HttpRequest req, ClaimsPrincipal p, AppDb db, CancellationToken ct) =>
{
    if (!req.HasFormContentType) return Results.BadRequest(new { errors = new { file = "Send multipart/form-data." } });
    var form = await req.ReadFormAsync(ct);
    var file = form.Files.GetFile("file");
    var ext = file is null ? "" : Path.GetExtension(file.FileName).ToLowerInvariant();
    string? fileErr = file is null || file.Length == 0 ? "A file is required."
        : ext is not (".txt" or ".vtt" or ".md") ? "Only .txt, .vtt and .md files are allowed."
        : file.Length > 1_000_000 ? "File must be 1 MB or smaller." : null;
    string? text = null;
    if (fileErr is null)
    {
        using var reader = new StreamReader(file!.OpenReadStream(), Encoding.UTF8);
        text = await reader.ReadToEndAsync(ct);
    }
    var title = form["title"].ToString();
    if (string.IsNullOrWhiteSpace(title) && file is not null) title = Path.GetFileNameWithoutExtension(file.FileName);
    var date = form["date"].ToString();
    if (string.IsNullOrWhiteSpace(date)) date = DateTime.UtcNow.ToString("yyyy-MM-dd");
    if (V.Check(("file", fileErr), ("title", V.Title(title)), ("date", V.Date(date)),
                ("transcript", fileErr is null ? V.Transcript(text) : null)) is { } bad) return bad;
    var m = await CreateMeeting(db, Uid(p), title, date, text!);
    return Results.Created($"/api/meetings/{m.Id}", m.ToDetailDto());
}).DisableAntiforgery();

//updating a meeting. checks whatever changes were made, saves and updates the meeting.
meetings.MapPut("/{id:int}", async (int id, MeetingUpdateReq r, ClaimsPrincipal p, AppDb db) =>
{
    if (V.Check(("title", r.Title is null ? null : V.Title(r.Title)), ("date", V.Date(r.Date, false)),
                ("summary", V.Text(r.Summary, "Summary", 5000)),
                ("decisions", r.Decisions?.Count > 50 || r.Decisions?.Any(d => d is null || d.Length > 1000) == true
                    ? "Max 50 decisions of 1000 characters each." : null)) is { } bad) return bad;
    var m = await Owned(db, p, id);
    if (m is null) return Results.NotFound();
    if (r.Title is not null) m.Title = r.Title.Trim();
    if (r.Date is not null) m.MeetingDate = V.ParseDate(r.Date)!.Value;
    if (r.Summary is not null) m.Summary = r.Summary.Trim();
    if (r.Decisions is not null)
        m.DecisionsJson = JsonSerializer.Serialize(r.Decisions.Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()));
    await db.SaveChangesAsync();
    return Results.Ok(m.ToDetailDto());
});

//deletes meeting and action items belonging to it
meetings.MapDelete("/{id:int}", async (int id, ClaimsPrincipal p, AppDb db) =>
{
    var m = await Owned(db, p, id);
    if (m is null) return Results.NotFound();
    db.Meetings.Remove(m);
    await db.SaveChangesAsync();
    return Results.NoContent();
});

//queues the meeting for ai analysis. if its already queued or being processed then it does nothing. 
//if it was already analyzed then it requeues it.
meetings.MapPost("/{id:int}/analyze", async (int id, ClaimsPrincipal p, AppDb db) =>
{
    var m = await Owned(db, p, id);
    if (m is null) return Results.NotFound();
    if (m.AnalysisStatus is not ("pending" or "processing"))
    {
        m.AnalysisStatus = "pending";
        m.AnalysisError = null;
        await db.SaveChangesAsync();
    }
    return Results.Accepted($"/api/meetings/{m.Id}", m.ToDetailDto());
});


//adds action item to one of the meetings.
//checks the details, sets owner and due date if given
//default status is todo. if status is given then it must be todo, in progress or done.
meetings.MapPost("/{id:int}/actions", async (int id, ActionReq r, ClaimsPrincipal p, AppDb db) =>
{
    if (ValidateAction(r, creating: true) is { } bad) return bad;
    var m = await Owned(db, p, id);
    if (m is null) return Results.NotFound();
    var a = new ActionItem
    {
        MeetingId = m.Id, UserId = m.UserId, Description = r.Description!.Trim(),
        Owner = Blank(r.Owner), DueDate = V.ParseDate(r.DueDate), Status = r.Status ?? "todo"
    };
    db.ActionItems.Add(a);
    await db.SaveChangesAsync();
    return Results.Created($"/api/actions/{a.Id}", a.ToDto(m.Title));
});

//updates action items, only changes fields that were edited
app.MapPut("/api/actions/{id:int}", async (int id, ActionReq r, ClaimsPrincipal p, AppDb db) =>
{
    if (ValidateAction(r, creating: false) is { } bad) return bad;
    var a = await db.ActionItems.FirstOrDefaultAsync(x => x.Id == id && x.UserId == Uid(p));
    if (a is null) return Results.NotFound();
    if (r.Description is not null) a.Description = r.Description.Trim();
    if (r.Owner is not null) a.Owner = Blank(r.Owner);
    if (r.DueDate is not null) a.DueDate = V.ParseDate(r.DueDate);
    if (r.Status is not null) a.Status = r.Status;
    await db.SaveChangesAsync();
    var title = await db.Meetings.Where(m => m.Id == a.MeetingId).Select(m => m.Title).FirstAsync();
    return Results.Ok(a.ToDto(title));
});

//deletes action item
app.MapDelete("/api/actions/{id:int}", async (int id, ClaimsPrincipal p, AppDb db) =>
{
    var a = await db.ActionItems.FirstOrDefaultAsync(x => x.Id == id && x.UserId == Uid(p));
    if (a is null) return Results.NotFound();
    db.ActionItems.Remove(a);
    await db.SaveChangesAsync();
    return Results.NoContent();
});

//applies requested filters
//auto hides completed tasks if no status is specififed. sorts tasks by due date
app.MapGet("/api/actions", async (string? status, string? owner, bool? overdue, int? meetingId, ClaimsPrincipal p, AppDb db) =>
{
    if (V.Check(("status", status is null or "all" ? null : V.Status(status)), ("owner", V.Text(owner, "Owner", 100))) is { } bad) return bad;
    var q = db.ActionItems.Where(a => a.UserId == Uid(p));
    q = status switch { null => q.Where(a => a.Status != "done"), "all" => q, _ => q.Where(a => a.Status == status) };
    if (!string.IsNullOrWhiteSpace(owner)) q = q.Where(a => a.Owner != null && EF.Functions.Like(a.Owner, $"%{owner.Trim()}%"));
    if (meetingId is not null) q = q.Where(a => a.MeetingId == meetingId);
    if (overdue == true)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        q = q.Where(a => a.DueDate != null && a.DueDate < today && a.Status != "done");
    }
    var titles = await db.Meetings.Where(m => m.UserId == Uid(p)).ToDictionaryAsync(m => m.Id, m => m.Title);
    return Results.Ok((await q.OrderBy(a => a.DueDate == null).ThenBy(a => a.DueDate).ThenBy(a => a.Id).ToListAsync())
        .Select(a => a.ToDto(titles.GetValueOrDefault(a.MeetingId))));
});

app.Run();

//finds meeting only if it belongs to the signed in user
static Task<Meeting?> Owned(AppDb db, ClaimsPrincipal p, int id) =>
    db.Meetings.Include(m => m.Actions).FirstOrDefaultAsync(m => m.Id == id && m.UserId == int.Parse(p.FindFirstValue("sub")!));

//turns empty text to null and trims the rest. used for owner field on action items
static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

//checks action items fields
static IResult? ValidateAction(ActionReq r, bool creating) => V.Check(
    ("description", V.Text(r.Description, "Description", 500, required: creating || r.Description is not null)),
    ("owner", V.Text(r.Owner, "Owner", 100)),
    ("dueDate", V.Date(r.DueDate, false)),
    ("status", V.Status(r.Status)));

//saves a meeting and its transcript to the db. used by both the text and file upload endpoints
static async Task<Meeting> CreateMeeting(AppDb db, int userId, string title, string date, string transcript)
{
    var m = new Meeting { UserId = userId, Title = title.Trim(), MeetingDate = V.ParseDate(date)!.Value, Transcript = transcript };
    db.Meetings.Add(m);
    await db.SaveChangesAsync();
    return m;
}

public partial class Program { }
