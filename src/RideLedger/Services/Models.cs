namespace RideLedger.Services;

public static class Lookups
{
    public static readonly string[] ExpenseCategories =
        ["Fuel", "Stay", "Food", "Tolls & permits", "Support vehicle", "Repairs", "Other"];

    public static readonly string[] BloodGroups =
        ["A+", "A-", "B+", "B-", "AB+", "AB-", "O+", "O-", "Unknown"];
}

public class Rider
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Vehicle { get; set; } = "";
    public string? Intercom { get; set; }
    public string BloodGroup { get; set; } = "";
    public string Phone { get; set; } = "";
    public string EmergencyPhone { get; set; } = "";
    /// <summary>Optional. When someone signs up with this email, their login is linked to this rider.</summary>
    public string? Email { get; set; }
    /// <summary>member or admin. A linked login always has the same role.</summary>
    public string ClubRole { get; set; } = "member";

    public bool IsAdmin => ClubRole == "admin";
}

public class RideRiderRef
{
    public Guid RiderId { get; set; }
}

public enum RidePhase { Upcoming, Live, Past }

public class Ride
{
    public Guid Id { get; set; }
    public string? Name { get; set; }
    public string FromPlace { get; set; } = "";
    public string ToPlace { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public Guid? AccountantId { get; set; }
    public List<RideRiderRef> RideRiders { get; set; } = [];

    public IEnumerable<Guid> RiderIds => RideRiders.Select(r => r.RiderId);
    public int Days => EndDate.DayNumber - StartDate.DayNumber + 1;

    public RidePhase Phase(DateOnly today) =>
        EndDate < today ? RidePhase.Past : StartDate <= today ? RidePhase.Live : RidePhase.Upcoming;
}

public class Expense
{
    public Guid Id { get; set; }
    public Guid RideId { get; set; }
    public DateOnly SpentOn { get; set; }
    public string Category { get; set; } = "";
    public string? Description { get; set; }
    public decimal Amount { get; set; }
    public Guid? PaidBy { get; set; }
}

public class Profile
{
    public Guid Id { get; set; }
    public string Email { get; set; } = "";
    public string Role { get; set; } = "member";
    public Guid? RiderId { get; set; }

    public bool IsAdmin => Role == "admin";
}
