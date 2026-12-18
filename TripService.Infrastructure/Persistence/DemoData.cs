using TripService.Domain.Entities;

namespace TripService.Infrastructure.Persistence;

public static class DemoData
{
    public static async Task<int> CreateAsync(AppDbContext db, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);
        var user = NewDemoUser("Тестовый путешественник");
        var organizer = NewDemoUser("Мария");

        var kazan = new Trip { Name = "Выходные в Казани", StartDate = today, EndDate = today.AddDays(3) };
        var petersburg = new Trip
        {
            Name = "Летим в Санкт-Петербург", StartDate = today.AddDays(7), EndDate = today.AddDays(11)
        };
        var tomsk = new Trip { Name = "Летние дни в Томске", StartDate = today.AddDays(-16), EndDate = today.AddDays(-12) };
        var weekend = new Trip { Name = "Прогулка по Нижнему Новгороду", StartDate = today.AddDays(4), EndDate = today.AddDays(6) };

        var kazanOwner = Member(kazan, user, "Owner", "Accepted");
        var anna = new TripMember { Trip = kazan, VirtualName = "Анна", Role = "Member", Status = "Accepted" };
        var ivan = new TripMember { Trip = kazan, VirtualName = "Иван", Role = "Member", Status = "Accepted" };
        var tomskOwner = Member(tomsk, user, "Owner", "Accepted");
        db.TripMembers.AddRange(kazanOwner, anna, ivan, tomskOwner,
            Member(petersburg, user, "Owner", "Accepted"),
            Member(weekend, organizer, "Owner", "Accepted"),
            Member(weekend, user, "Member", "Pending"));

        AddExpense(db, kazan, kazanOwner, "Ужин на Баумана", "Food", 3600, now, kazanOwner, anna, ivan);
        AddExpense(db, kazan, anna, "Такси до отеля", "Transport", 900, now, kazanOwner, anna, ivan);
        AddExpense(db, tomsk, tomskOwner, "Кофе в центре", "Food", 480, now.AddDays(-15), tomskOwner);

        db.TripActivities.AddRange(
            new TripActivity { Trip = kazan, Title = "Казанский кремль", Type = "Sight", Location = "Казань, Кремль" },
            new TripActivity { Trip = kazan, Title = "Вечерняя прогулка", Type = "Event", Location = "Кремлёвская набережная" },
            new TripActivity
            {
                Trip = petersburg, Title = "Рейс Москва → Санкт-Петербург", Type = "Flight",
                Location = "Пулково", ScheduledAt = now.Date.AddDays(7).AddHours(9)
            });
        db.Logs.AddRange(
            new Log { Trip = kazan, User = user, ActionType = "TripCreated", ActionMessage = "Создана поездка", Timestamp = now },
            new Log { Trip = kazan, User = user, ActionType = "ActivityAdded", ActionMessage = "Добавлен Казанский кремль", Timestamp = now },
            new Log { Trip = kazan, User = user, ActionType = "ExpenseCreated", ActionMessage = "Добавлен ужин на Баумана", Amount = 3600, Timestamp = now });

        await db.SaveChangesAsync(ct);
        return user.Id;
    }

    private static User NewDemoUser(string name) =>
        new() { Name = name, Phone = "demo-" + Guid.NewGuid().ToString("N")[..15] };

    private static TripMember Member(Trip trip, User user, string role, string status) =>
        new() { Trip = trip, User = user, Role = role, Status = status };

    private static void AddExpense(AppDbContext db, Trip trip, TripMember payer, string title,
        string category, decimal amount, DateTime timestamp, params TripMember[] members)
    {
        var expense = new Expense { Trip = trip, PaidByMember = payer, Title = title, Category = category, Amount = amount, CreatedAt = timestamp };
        db.ExpenseSplits.AddRange(members.Select(member => new ExpenseSplit
        {
            Expense = expense, Member = member, ShareAmount = amount / members.Length
        }));
    }
}
