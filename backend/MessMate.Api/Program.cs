using Microsoft.Data.Sqlite;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
        policy.AllowAnyOrigin()
              .AllowAnyHeader()
              .AllowAnyMethod());
});

var app = builder.Build();
app.UseCors("AllowFrontend");

var dbPath = Path.Combine(AppContext.BaseDirectory, "messmate.db");
var cs = new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();

InitDb(cs);
SeedIfEmpty(cs);

Member Current(HttpRequest req)
{
    if (!req.Headers.TryGetValue("X-User-Id", out var value)) return null;
    return int.TryParse(value.ToString(), out var id) ? Db.GetMember(cs, id) : null;
}

bool IsManager(Member member) => member.Role.Equals("manager", StringComparison.OrdinalIgnoreCase);

IResult UnauthorizedJson() => Results.Json(new { message = "Login required" }, statusCode: StatusCodes.Status401Unauthorized);
IResult ForbiddenJson() => Results.Json(new { message = "Manager permission required" }, statusCode: StatusCodes.Status403Forbidden);

app.MapGet("/", () => Results.Ok(new { status = "MessMate API running", database = dbPath }));
app.MapGet("/api/test", () => Results.Ok(new { message = "Backend connected", database = "SQLite persistent", features = "login roles toggle poll" }));

app.MapPost("/api/auth/login", (LoginRequest input) =>
{
    var member = Db.Login(cs, input.Username ?? "", input.Password ?? "");
    return member == null
        ? Results.Json(new { message = "Invalid username or password" }, statusCode: StatusCodes.Status401Unauthorized)
        : Results.Ok(new { member });
});

app.MapPost("/api/auth/register", (RegisterRequest input) =>
{
    if (string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("Name is required");
    if (string.IsNullOrWhiteSpace(input.Username)) return Results.BadRequest("Username is required");
    if (string.IsNullOrWhiteSpace(input.Password)) return Results.BadRequest("Password is required");
    if (Db.UsernameExists(cs, input.Username.Trim())) return Results.BadRequest("Username already exists");

    var member = Db.AddMember(cs, input.Name.Trim(), input.Username.Trim(), "member", input.Password.Trim());
    return Results.Ok(new { member });
});

app.MapGet("/api/members", () => Results.Ok(Db.ListMembers(cs)));

app.MapPost("/api/members", (HttpRequest req, MemberCreate input) =>
{
    var user = Current(req);
    if (user == null) return UnauthorizedJson();
    if (!IsManager(user)) return ForbiddenJson();
    if (string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("Name is required");

    var role = NormalizeRole(input.Role);
    var username = string.IsNullOrWhiteSpace(input.Username) ? MakeUsername(input.Name) : input.Username.Trim();
    if (Db.UsernameExists(cs, username)) return Results.BadRequest("Username already exists");
    var password = string.IsNullOrWhiteSpace(input.Password) ? "1234" : input.Password.Trim();
    var member = Db.AddMember(cs, input.Name.Trim(), username, role, password);
    return Results.Ok(member);
});

app.MapPut("/api/members/{id:int}/role", (HttpRequest req, int id, RoleUpdate input) =>
{
    var user = Current(req);
    if (user == null) return UnauthorizedJson();
    if (!IsManager(user)) return ForbiddenJson();

    var role = NormalizeRole(input.Role);
    Db.UpdateRole(cs, id, role);
    return Results.Ok(Db.GetMember(cs, id));
});

app.MapPut("/api/members/{id:int}/password", (HttpRequest req, int id, PasswordUpdate input) =>
{
    var user = Current(req);
    if (user == null) return UnauthorizedJson();
    if (!IsManager(user) && user.Id != id) return Results.Forbid();
    if (string.IsNullOrWhiteSpace(input.Password)) return Results.BadRequest("Password is required");

    Db.UpdatePassword(cs, id, input.Password.Trim());
    return Results.Ok(new { success = true });
});

app.MapDelete("/api/members/{id:int}", (HttpRequest req, int id) =>
{
    var user = Current(req);
    if (user == null) return UnauthorizedJson();
    if (!IsManager(user)) return ForbiddenJson();
    if (user.Id == id) return Results.BadRequest("Manager cannot delete own account while logged in");

    Db.DeleteMember(cs, id);
    return Results.Ok(new { success = true });
});

app.MapGet("/api/meals", (int? year, int? month, int? memberId) => Results.Ok(Db.ListMeals(cs, year, month, memberId)));

app.MapPost("/api/meals", (HttpRequest req, MealVoteCreate input) =>
{
    var user = Current(req);
    if (user == null) return UnauthorizedJson();
    if (!Db.MemberExists(cs, input.MemberId)) return Results.BadRequest("Member not found");
    if (!IsManager(user) && user.Id != input.MemberId) return Results.Forbid();
    if (!DateTime.TryParse(input.Date, out _)) return Results.BadRequest("Invalid date");

    var vote = Db.UpsertMeal(cs, input);
    return Results.Ok(vote);
});

app.MapDelete("/api/meals/{id:int}", (HttpRequest req, int id) =>
{
    var user = Current(req);
    if (user == null) return UnauthorizedJson();
    if (!IsManager(user)) return ForbiddenJson();

    Db.Delete(cs, "Meals", id);
    return Results.Ok(new { success = true });
});

app.MapGet("/api/expenses", (int? year, int? month) => Results.Ok(Db.ListExpenses(cs, year, month)));

app.MapPost("/api/expenses", (HttpRequest req, ExpenseCreate input) =>
{
    var user = Current(req);
    if (user == null) return UnauthorizedJson();
    if (!IsManager(user)) return ForbiddenJson();
    if (input.Amount <= 0) return Results.BadRequest("Amount must be greater than zero");

    var item = Db.AddExpense(cs, input);
    return Results.Ok(item);
});

app.MapDelete("/api/expenses/{id:int}", (HttpRequest req, int id) =>
{
    var user = Current(req);
    if (user == null) return UnauthorizedJson();
    if (!IsManager(user)) return ForbiddenJson();

    Db.Delete(cs, "Expenses", id);
    return Results.Ok(new { success = true });
});

app.MapGet("/api/contributions", (int? year, int? month, int? memberId) => Results.Ok(Db.ListContributions(cs, year, month, memberId)));

app.MapPost("/api/contributions", (HttpRequest req, ContributionCreate input) =>
{
    var user = Current(req);
    if (user == null) return UnauthorizedJson();
    if (!IsManager(user)) return ForbiddenJson();
    if (!Db.MemberExists(cs, input.MemberId)) return Results.BadRequest("Member not found");
    if (input.Amount <= 0) return Results.BadRequest("Amount must be greater than zero");

    var item = Db.AddContribution(cs, input);
    return Results.Ok(item);
});

app.MapDelete("/api/contributions/{id:int}", (HttpRequest req, int id) =>
{
    var user = Current(req);
    if (user == null) return UnauthorizedJson();
    if (!IsManager(user)) return ForbiddenJson();

    Db.Delete(cs, "Contributions", id);
    return Results.Ok(new { success = true });
});

app.MapGet("/api/report", (int year, int month) => Results.Ok(Db.BuildReport(cs, year, month)));

app.Run();

static string NormalizeRole(string role)
{
    return (role ?? "member").Trim().ToLowerInvariant() == "manager" ? "manager" : "member";
}

static string MakeUsername(string name)
{
    return new string((name ?? "member").Trim().ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
}

static void InitDb(string cs)
{
    using var con = new SqliteConnection(cs);
    con.Open();

    var sql = @"
CREATE TABLE IF NOT EXISTS Members(
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL,
    Role TEXT NOT NULL DEFAULT 'member'
);
CREATE TABLE IF NOT EXISTS Meals(
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    MemberId INTEGER NOT NULL,
    Date TEXT NOT NULL,
    Lunch INTEGER NOT NULL,
    Dinner INTEGER NOT NULL,
    GuestLunch INTEGER NOT NULL DEFAULT 0,
    GuestDinner INTEGER NOT NULL DEFAULT 0,
    UNIQUE(MemberId, Date)
);
CREATE TABLE IF NOT EXISTS Expenses(
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Date TEXT NOT NULL,
    Amount REAL NOT NULL,
    Note TEXT NOT NULL,
    AddedByMemberId INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS Contributions(
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    MemberId INTEGER NOT NULL,
    Date TEXT NOT NULL,
    Amount REAL NOT NULL,
    Note TEXT NOT NULL
);";

    using var cmd = con.CreateCommand();
    cmd.CommandText = sql;
    cmd.ExecuteNonQuery();

    EnsureColumn(con, "Members", "Pin", "TEXT NOT NULL DEFAULT '1234'");
    EnsureColumn(con, "Members", "Username", "TEXT");
    EnsureColumn(con, "Members", "Password", "TEXT NOT NULL DEFAULT '1234'");

    using var fill = con.CreateCommand();
    fill.CommandText = "UPDATE Members SET Username = lower(replace(Name, ' ', '')) WHERE Username IS NULL OR Username = ''; UPDATE Members SET Password = Pin WHERE Password IS NULL OR Password = '';";
    fill.ExecuteNonQuery();
}

static void EnsureColumn(SqliteConnection con, string table, string column, string definition)
{
    using var check = con.CreateCommand();
    check.CommandText = $"PRAGMA table_info({table})";
    using var r = check.ExecuteReader();
    while (r.Read())
    {
        if (r.GetString(1).Equals(column, StringComparison.OrdinalIgnoreCase)) return;
    }

    using var alter = con.CreateCommand();
    alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition}";
    alter.ExecuteNonQuery();
}

static void SeedIfEmpty(string cs)
{
    using var con = new SqliteConnection(cs);
    con.Open();

    using var check = con.CreateCommand();
    check.CommandText = "SELECT COUNT(*) FROM Members";
    if ((long)check.ExecuteScalar()! > 0) return;

    var names = new[] { "Pavel", "Anan", "Ansaree", "Injamam", "Nahi" };
    for (var i = 0; i < names.Length; i++)
    {
        using var c = con.CreateCommand();
        c.CommandText = "INSERT INTO Members(Name,Role,Pin,Username,Password) VALUES($n,$r,'1234',$u,'1234')";
        c.Parameters.AddWithValue("$n", names[i]);
        c.Parameters.AddWithValue("$r", i == 0 ? "manager" : "member");
        c.Parameters.AddWithValue("$u", names[i].ToLowerInvariant());
        c.ExecuteNonQuery();
    }
}

static class Db
{
    static SqliteConnection Open(string cs)
    {
        var c = new SqliteConnection(cs);
        c.Open();
        return c;
    }

    public static bool MemberExists(string cs, int id)
    {
        using var con = Open(cs);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Members WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        return (long)cmd.ExecuteScalar()! > 0;
    }

    public static Member Login(string cs, string username, string password)
    {
        using var con = Open(cs);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT Id,Name,Role,COALESCE(Username, lower(replace(Name, ' ', ''))) FROM Members WHERE lower(COALESCE(Username, Name))=lower($u) AND (Password=$p OR Pin=$p)";
        cmd.Parameters.AddWithValue("$u", username.Trim());
        cmd.Parameters.AddWithValue("$p", password);
        using var r = cmd.ExecuteReader();
        return r.Read() ? new Member(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3)) : null;
    }

    public static bool UsernameExists(string cs, string username)
    {
        using var con = Open(cs);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Members WHERE lower(COALESCE(Username,''))=lower($u)";
        cmd.Parameters.AddWithValue("$u", username.Trim());
        return (long)cmd.ExecuteScalar()! > 0;
    }

    public static Member GetMember(string cs, int id)
    {
        using var con = Open(cs);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT Id,Name,Role,COALESCE(Username, lower(replace(Name, ' ', ''))) FROM Members WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? new Member(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3)) : null;
    }

    public static List<Member> ListMembers(string cs)
    {
        using var con = Open(cs);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT Id,Name,Role,COALESCE(Username, lower(replace(Name, ' ', ''))) FROM Members ORDER BY Id";
        using var r = cmd.ExecuteReader();
        var list = new List<Member>();
        while (r.Read()) list.Add(new Member(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3)));
        return list;
    }

    public static Member AddMember(string cs, string name, string username, string role, string password)
    {
        using var con = Open(cs);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "INSERT INTO Members(Name,Role,Pin,Username,Password) VALUES($n,$r,$p,$u,$p); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$r", role);
        cmd.Parameters.AddWithValue("$u", username);
        cmd.Parameters.AddWithValue("$p", password);
        var id = Convert.ToInt32((long)cmd.ExecuteScalar()!);
        return new Member(id, name, role, username);
    }

    public static void UpdateRole(string cs, int id, string role)
    {
        using var con = Open(cs);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "UPDATE Members SET Role=$r WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$r", role);
        cmd.ExecuteNonQuery();
    }

    public static void UpdatePassword(string cs, int id, string password)
    {
        using var con = Open(cs);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "UPDATE Members SET Password=$p, Pin=$p WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$p", password);
        cmd.ExecuteNonQuery();
    }

    public static void DeleteMember(string cs, int id)
    {
        using var con = Open(cs);
        using var tx = con.BeginTransaction();
        foreach (var s in new[]
        {
            "DELETE FROM Meals WHERE MemberId=$id",
            "DELETE FROM Contributions WHERE MemberId=$id",
            "DELETE FROM Members WHERE Id=$id"
        })
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = s;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public static List<MealVote> ListMeals(string cs, int? year, int? month, int? memberId)
    {
        using var con = Open(cs);
        var where = "1=1";
        if (year.HasValue && month.HasValue) where += " AND Date LIKE $p";
        if (memberId.HasValue) where += " AND MemberId=$m";

        using var cmd = con.CreateCommand();
        cmd.CommandText = $"SELECT Id,MemberId,Date,Lunch,Dinner,GuestLunch,GuestDinner FROM Meals WHERE {where} ORDER BY Date DESC, MemberId";
        if (year.HasValue && month.HasValue) cmd.Parameters.AddWithValue("$p", $"{year}-{month:D2}%");
        if (memberId.HasValue) cmd.Parameters.AddWithValue("$m", memberId.Value);

        using var r = cmd.ExecuteReader();
        var list = new List<MealVote>();
        while (r.Read())
        {
            list.Add(new MealVote(r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetInt32(3) == 1, r.GetInt32(4) == 1, r.GetInt32(5), r.GetInt32(6)));
        }
        return list;
    }

    public static MealVote UpsertMeal(string cs, MealVoteCreate i)
    {
        using var con = Open(cs);
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"
INSERT INTO Meals(MemberId,Date,Lunch,Dinner,GuestLunch,GuestDinner)
VALUES($m,$d,$l,$di,$gl,$gd)
ON CONFLICT(MemberId,Date) DO UPDATE SET
    Lunch=$l,
    Dinner=$di,
    GuestLunch=$gl,
    GuestDinner=$gd;
SELECT Id FROM Meals WHERE MemberId=$m AND Date=$d;";
        cmd.Parameters.AddWithValue("$m", i.MemberId);
        cmd.Parameters.AddWithValue("$d", i.Date);
        cmd.Parameters.AddWithValue("$l", i.Lunch ? 1 : 0);
        cmd.Parameters.AddWithValue("$di", i.Dinner ? 1 : 0);
        cmd.Parameters.AddWithValue("$gl", Math.Max(0, i.GuestLunch));
        cmd.Parameters.AddWithValue("$gd", Math.Max(0, i.GuestDinner));
        var id = Convert.ToInt32((long)cmd.ExecuteScalar()!);
        return new MealVote(id, i.MemberId, i.Date, i.Lunch, i.Dinner, Math.Max(0, i.GuestLunch), Math.Max(0, i.GuestDinner));
    }

    public static List<Expense> ListExpenses(string cs, int? year, int? month)
    {
        using var con = Open(cs);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT Id,Date,Amount,Note,AddedByMemberId FROM Expenses WHERE ($p IS NULL OR Date LIKE $p) ORDER BY Date DESC";
        cmd.Parameters.AddWithValue("$p", year.HasValue && month.HasValue ? $"{year}-{month:D2}%" : DBNull.Value);
        using var r = cmd.ExecuteReader();
        var list = new List<Expense>();
        while (r.Read()) list.Add(new Expense(r.GetInt32(0), r.GetString(1), r.GetDouble(2), r.GetString(3), r.GetInt32(4)));
        return list;
    }

    public static Expense AddExpense(string cs, ExpenseCreate i)
    {
        using var con = Open(cs);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "INSERT INTO Expenses(Date,Amount,Note,AddedByMemberId) VALUES($d,$a,$n,$b); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$d", i.Date);
        cmd.Parameters.AddWithValue("$a", i.Amount);
        cmd.Parameters.AddWithValue("$n", i.Note ?? "");
        cmd.Parameters.AddWithValue("$b", i.AddedByMemberId);
        var id = Convert.ToInt32((long)cmd.ExecuteScalar()!);
        return new Expense(id, i.Date, i.Amount, i.Note ?? "", i.AddedByMemberId);
    }

    public static List<Contribution> ListContributions(string cs, int? year, int? month, int? memberId)
    {
        using var con = Open(cs);
        var where = "1=1";
        if (year.HasValue && month.HasValue) where += " AND Date LIKE $p";
        if (memberId.HasValue) where += " AND MemberId=$m";

        using var cmd = con.CreateCommand();
        cmd.CommandText = $"SELECT Id,MemberId,Date,Amount,Note FROM Contributions WHERE {where} ORDER BY Date DESC";
        if (year.HasValue && month.HasValue) cmd.Parameters.AddWithValue("$p", $"{year}-{month:D2}%");
        if (memberId.HasValue) cmd.Parameters.AddWithValue("$m", memberId.Value);

        using var r = cmd.ExecuteReader();
        var list = new List<Contribution>();
        while (r.Read()) list.Add(new Contribution(r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetDouble(3), r.GetString(4)));
        return list;
    }

    public static Contribution AddContribution(string cs, ContributionCreate i)
    {
        using var con = Open(cs);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "INSERT INTO Contributions(MemberId,Date,Amount,Note) VALUES($m,$d,$a,$n); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$m", i.MemberId);
        cmd.Parameters.AddWithValue("$d", i.Date);
        cmd.Parameters.AddWithValue("$a", i.Amount);
        cmd.Parameters.AddWithValue("$n", i.Note ?? "");
        var id = Convert.ToInt32((long)cmd.ExecuteScalar()!);
        return new Contribution(id, i.MemberId, i.Date, i.Amount, i.Note ?? "");
    }

    public static void Delete(string cs, string table, int id)
    {
        if (!new[] { "Meals", "Expenses", "Contributions" }.Contains(table)) return;
        using var con = Open(cs);
        using var cmd = con.CreateCommand();
        cmd.CommandText = $"DELETE FROM {table} WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public static object BuildReport(string cs, int year, int month)
    {
        var members = ListMembers(cs);
        var meals = ListMeals(cs, year, month, null);
        var expenses = ListExpenses(cs, year, month);
        var contributions = ListContributions(cs, year, month, null);

        var totalExpense = expenses.Sum(x => x.Amount);
        var totalContribution = contributions.Sum(x => x.Amount);
        var totalMeals = meals.Sum(x => (x.Lunch ? 1 : 0) + (x.Dinner ? 1 : 0) + x.GuestLunch + x.GuestDinner);
        var rate = totalMeals == 0 ? 0 : totalExpense / totalMeals;

        var rows = members.Select(m =>
        {
            var mm = meals.Where(x => x.MemberId == m.Id).ToList();
            var lunch = mm.Count(x => x.Lunch);
            var dinner = mm.Count(x => x.Dinner);
            var guestLunch = mm.Sum(x => x.GuestLunch);
            var guestDinner = mm.Sum(x => x.GuestDinner);
            var memberMeals = lunch + dinner + guestLunch + guestDinner;
            var paid = contributions.Where(x => x.MemberId == m.Id).Sum(x => x.Amount);
            var cost = memberMeals * rate;

            return new
            {
                memberId = m.Id,
                name = m.Name,
                role = m.Role,
                lunch,
                dinner,
                guestLunch,
                guestDinner,
                totalMeals = memberMeals,
                paid = Math.Round(paid, 2),
                cost = Math.Round(cost, 2),
                balance = Math.Round(paid - cost, 2)
            };
        }).ToList();

        return new
        {
            year,
            month,
            totalExpense = Math.Round(totalExpense, 2),
            totalContribution = Math.Round(totalContribution, 2),
            systemBalance = Math.Round(totalContribution - totalExpense, 2),
            totalMeals,
            ratePerMeal = Math.Round(rate, 2),
            checksum = Math.Round(rows.Sum(x => x.balance), 2),
            members = rows,
            expenses,
            contributions,
            meals
        };
    }
}

record Member(int Id, string Name, string Role, string Username);
record LoginRequest(string Username, string Password);
record RegisterRequest(string Name, string Username, string Password);
record MemberCreate(string Name, string Username, string Role, string Password);
record RoleUpdate(string Role);
record PasswordUpdate(string Password);
record MealVote(int Id, int MemberId, string Date, bool Lunch, bool Dinner, int GuestLunch, int GuestDinner);
record MealVoteCreate(int MemberId, string Date, bool Lunch, bool Dinner, int GuestLunch, int GuestDinner);
record Expense(int Id, string Date, double Amount, string Note, int AddedByMemberId);
record ExpenseCreate(string Date, double Amount, string Note, int AddedByMemberId);
record Contribution(int Id, int MemberId, string Date, double Amount, string Note);
record ContributionCreate(int MemberId, string Date, double Amount, string Note);
