using Erp.Domain.Exceptions;

namespace Erp.Domain.Entities;

public class Branch : Common.BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? Phone { get; set; }

    /// <summary>Free text, because opening hours are not one shape: "Sat-Thu 09:00-18:00", "24 hours".</summary>
    public string? WorkingHours { get; set; }

    /// <summary>The person in charge, by name. Not a foreign key: a manager is an employee who may leave,
    /// and the branch's profile must survive them.</summary>
    public string? ManagerName { get; set; }

    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    public bool IsActive { get; set; } = true;

    public ICollection<Warehouse> Warehouses { get; set; } = new List<Warehouse>();
    public ICollection<Employee> Employees { get; set; } = new List<Employee>();
    public ICollection<Order> Orders { get; set; } = new List<Order>();

    /// <summary>True when the branch can be placed on a map.</summary>
    public bool HasCoordinates => Latitude.HasValue && Longitude.HasValue;

    /// <summary>
    /// Sets the map position. The pair is all or nothing, and 0,0 is refused: it is the middle of the
    /// Atlantic, and in practice it is what a form sends when nobody filled the field in, which would put
    /// every branch on one spot in the ocean instead of showing an honest "not placed yet".
    /// </summary>
    public void SetCoordinates(double? latitude, double? longitude)
    {
        if (latitude.HasValue != longitude.HasValue)
            throw new DomainException(
                "Latitude and longitude must be given together, or both left empty.", "branch_coordinates_incomplete");

        if (latitude is { } lat && (double.IsNaN(lat) || lat < -90d || lat > 90d))
            throw new DomainException("Latitude must be between -90 and 90.", "branch_latitude_out_of_range");

        if (longitude is { } lon && (double.IsNaN(lon) || lon < -180d || lon > 180d))
            throw new DomainException("Longitude must be between -180 and 180.", "branch_longitude_out_of_range");

        if (latitude is 0d && longitude is 0d)
            throw new DomainException(
                "0,0 is not a real branch location. Leave the coordinates empty if the branch is not placed yet.",
                "branch_coordinates_origin");

        Latitude = latitude;
        Longitude = longitude;
    }

    /// <summary>Working hours and the manager's name: free text, bounded where the column is bounded.</summary>
    public void SetProfileText(string? workingHours, string? managerName)
    {
        WorkingHours = Trim(workingHours, 120, "workingHours");
        ManagerName = Trim(managerName, 120, "managerName");
    }

    private static string? Trim(string? value, int maxLength, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
            throw new DomainException(
                $"{field} cannot be longer than {maxLength} characters.", "branch_profile_text_too_long");

        return trimmed;
    }
}
