using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace AirlineSystem.Models;

#nullable disable warnings

// View Models ----------------------------------------------------------------

public class LoginVM
{
    [StringLength(100)]
    [EmailAddress]
    public string Email { get; set; }

    [StringLength(100, MinimumLength = 5)]
    [DataType(DataType.Password)]
    public string Password { get; set; }

    public bool RememberMe { get; set; }
}

public class LoginSmsVM
{
    [DisplayName("Phone Number")]
    [RegularExpression(@"^01\d-\d{7,8}$", ErrorMessage = "Format: 01x-xxxxxxx")]
    public string PhoneNumber { get; set; }
    [DisplayName("SMS OTP")]
    public string OtpCode { get; set; }
    public bool RememberMe { get; set; }

}
public class RegisterVM
{
    [StringLength(100)]
    [EmailAddress]
    [Remote("CheckEmail", "Account", ErrorMessage = "Duplicated {0}.")]
    public string Email { get; set; }

    [StringLength(100, MinimumLength = 5)]
    [DataType(DataType.Password)]
    public string Password { get; set; }

    [StringLength(100, MinimumLength = 5)]
    [Compare("Password")]
    [DataType(DataType.Password)]
    [DisplayName("Confirm Password")]
    public string Confirm { get; set; }

    [StringLength(100)]
    public string Name { get; set; }

    public IFormFile? Photo { get; set; }

    [Required]
    [RegularExpression(@"^01\d-\d{7,8}$", ErrorMessage = "Format: 01x-xxxxxxx")]
    public string PhoneNumber { get; set; }
    // IC format: 020512-10-1234
    [RegularExpression(@"^\d{6}-\d{2}-\d{4}$", ErrorMessage = "Format: xxxxxx-xx-xxxx")]
    public string? IC { get; set; }

    [StringLength(20)]
    [DisplayName("Passport Number")]
    [RegularExpression(@"^[A-Za-z]\d{8}$", ErrorMessage = "Format: 1 letter followed by 8 digits (e.g. A12345678)")]
    public string? PassportNo { get; set; }

    [DataType(DataType.Date)]
    [DisplayName("Passport Expiry Date")]
    [FutureDate(ErrorMessage = "Passport expiry date must be later than today.")]
    public DateOnly? PassportExpiry { get; set; }
    [Required(ErrorMessage = "Please enter the SMS OTP.")]
    [DisplayName("SMS OTP")]
    public string OtpCode { get; set; }
}

public class UpdatePasswordVM
{
    [StringLength(100, MinimumLength = 5)]
    [DataType(DataType.Password)]
    [DisplayName("Current Password")]
    public string Current { get; set; }

    [StringLength(100, MinimumLength = 5)]
    [DataType(DataType.Password)]
    [DisplayName("New Password")]
    public string New { get; set; }

    [StringLength(100, MinimumLength = 5)]
    [Compare("New")]
    [DataType(DataType.Password)]
    [DisplayName("Confirm Password")]
    public string Confirm { get; set; }
}

public class NewPasswordVM
{
    public string Token { get; set; }

    [StringLength(100, MinimumLength = 5)]
    [DataType(DataType.Password)]
    [DisplayName("New Password")]
    public string New { get; set; }

    [StringLength(100, MinimumLength = 5)]
    [Compare("New")]
    [DataType(DataType.Password)]
    [DisplayName("Confirm Password")]
    public string Confirm { get; set; }
}

public class UpdateProfileVM
{
    public string? Email { get; set; }

    [StringLength(100)]
    public string Name { get; set; }

    public string? PhotoURL { get; set; }

    public IFormFile? Photo { get; set; }

    public bool RemovePhoto { get; set; }

    [DisplayName("Phone Number")]
    [RegularExpression(@"^01\d-\d{7,8}$", ErrorMessage = "Format: 01x-xxxxxxx")]
    public string? PhoneNumber { get; set; }

    [DisplayName("SMS OTP")]
    public string? OtpCode { get; set; }

    // IC format: 020512-10-1234
    [RegularExpression(@"^\d{6}-\d{2}-\d{4}$", ErrorMessage = "Format: xxxxxx-xx-xxxx")]
    public string? IC { get; set; }

    [StringLength(20)]
    [DisplayName("Passport Number")]
    [RegularExpression(@"^[A-Za-z]\d{8}$", ErrorMessage = "Format: 1 letter followed by 8 digits (e.g. A12345678)")]
    public string? PassportNo { get; set; }

    [DataType(DataType.Date)]
    [DisplayName("Passport Expiry Date")]
    [FutureDate(ErrorMessage = "Passport expiry date must be later than today.")]
    public DateOnly? PassportExpiry { get; set; }
}

public class CreateAdminVM
{
    [Required]
    [StringLength(100)]
    [EmailAddress]
    public string Email { get; set; }

    [Required]
    [StringLength(100)]
    public string Name { get; set; }

    [Required]
    [StringLength(100, MinimumLength = 5)]
    [DataType(DataType.Password)]
    public string Password { get; set; }

    [Required]
    [StringLength(100, MinimumLength = 5)]
    [Compare("Password")]
    [DataType(DataType.Password)]
    [DisplayName("Confirm Password")]
    public string Confirm { get; set; }
}

public class EditAdminVM
{
    public int Id { get; set; }

    [Required]
    [StringLength(100)]
    [EmailAddress]
    public string Email { get; set; }

    [Required]
    [StringLength(100)]
    public string Name { get; set; }

    [StringLength(100, MinimumLength = 5)]
    [DataType(DataType.Password)]
    [DisplayName("New Password (optional)")]
    public string? NewPassword { get; set; }
}

public class ResetPasswordVM
{
    [StringLength(100)]
    [EmailAddress]
    public string Email { get; set; }
}

public class RecaptchaResult
{
    public bool Success { get; set; }

}
public class CreateFlightVM
{
    [DisplayName("Batch flight rows")]
    public string? BatchRows { get; set; }

    [DisplayName("Flight Number")]
    public string FlightNumber { get; set; } = "";

    [Range(1, int.MaxValue, ErrorMessage = "Select a flight company.")]
    [DisplayName("Flight Company")]
    public int FlightCompanyId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a departure airport.")]
    [DisplayName("Departure Airport")]
    public int DepartureAirportId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a destination airport.")]
    [DisplayName("Destination Airport")]
    public int ArrivalAirportId { get; set; }

    [Required]
    [DataType(DataType.DateTime)]
    [DisplayName("Departure Time")]
    public DateTime DepartureTime { get; set; }

    [Required]
    [DataType(DataType.DateTime)]
    [DisplayName("Arrival Time")]
    public DateTime ArrivalTime { get; set; }

    [Range(typeof(decimal), "1.00", "999999.99", ErrorMessage = "Base price must be at least RM 1.00.")]
    [DisplayName("Base Price (RM)")]
    public decimal BasePrice { get; set; }
}

public class AdminFlightTableVM
{
    public List<Flight> Flights { get; set; } = [];
    public int Page { get; set; }
    public int PageCount { get; set; }
    public int TotalFlights { get; set; }
    public int TotalAvailableFlights { get; set; }
    public string SearchBy { get; set; } = "DepartureCountry";
    public string SearchTerm { get; set; } = "";
    public string SortBy { get; set; } = "";
    public string SortDirection { get; set; } = "";
    public bool IsFiltered => !string.IsNullOrWhiteSpace(SearchTerm);
}

public class AdminSummaryVM
{
    public List<string> BookingMonthLabels { get; set; } = [];
    public List<int> BookingMonthCounts { get; set; } = [];
    public List<string> PopularRouteLabels { get; set; } = [];
    public List<int> PopularRouteCounts { get; set; } = [];
    public int TotalBookings { get; set; }
}

public class BookingListVM
{
    public List<Booking> Bookings { get; set; } = [];
    public string SearchReference { get; set; } = "";
    public string StatusFilter { get; set; } = "";
    public string SortBy { get; set; } = "BookingDate";
    public string SortDirection { get; set; } = "desc";
    public int Page { get; set; } = 1;
    public int PageCount { get; set; } = 1;
    public int TotalCount { get; set; }
    public bool IsAdmin { get; set; }
}

public class AdminFlightDetailVM
{
    public int FlightId { get; set; }

    [DisplayName("Flight Number")]
    public string FlightNumber { get; set; } = "";

    [Range(1, int.MaxValue, ErrorMessage = "Select a flight company.")]
    [DisplayName("Flight Company")]
    public int FlightCompanyId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a departure country.")]
    [DisplayName("Departure Country")]
    public int DepartureCountryId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a departure airport.")]
    [DisplayName("Departure Airport")]
    public int DepartureAirportId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a destination country.")]
    [DisplayName("Destination Country")]
    public int DestinationCountryId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a destination airport.")]
    [DisplayName("Destination Airport")]
    public int ArrivalAirportId { get; set; }

    [Required]
    [DataType(DataType.DateTime)]
    [DisplayName("Travel Date & Time")]
    public DateTime? DepartureDateTime { get; set; }

    [Required]
    [DataType(DataType.DateTime)]
    [DisplayName("Arrival Date & Time")]
    public DateTime? ArrivalDateTime { get; set; }

    [Range(typeof(decimal), "1.00", "999999.99", ErrorMessage = "Base price must be at least RM 1.00.")]
    [DisplayName("Base Price (RM)")]
    public decimal BasePrice { get; set; }

    public List<CountryOptionVM> Countries { get; set; } = [];
    public List<AirportOptionVM> Airports { get; set; } = [];
    public List<FlightCompany> FlightCompanies { get; set; } = [];
}

public class FlightSearchVM
{
    [Range(1, int.MaxValue, ErrorMessage = "Select a departure country.")]
    [DisplayName("From")]
    public int DepartureCountryId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a departure airport.")]
    [DisplayName("Departure Airport")]
    public int DepartureAirportId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a destination country.")]
    [DisplayName("To")]
    public int DestinationCountryId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Select a destination airport.")]
    [DisplayName("Destination Airport")]
    public int DestinationAirportId { get; set; }

    [Required]
    [DataType(DataType.Date)]
    [DisplayName("Travel Date")]
    public DateOnly? TravelDate { get; set; }

    [Range(1, 9)]
    [DisplayName("Number of Passengers")]
    public int Pax { get; set; } = 1;

    public List<CountryOptionVM> Countries { get; set; } = [];
    public List<AirportOptionVM> Airports { get; set; } = [];
}

public record CountryOptionVM(int CountryId, string CountryName, string CountryCode);
public record AirportOptionVM(int AirportId, string AirportName, int CountryId);

public class FlightSearchResultVM
{
    public FlightSearchVM Search { get; set; } = new();
    public List<Flight> Flights { get; set; } = [];
}

public class SelectSeatVM
{
    public Flight Flight { get; set; } = null!;
    public List<Seat> Seats { get; set; } = [];
    public int Pax { get; set; }
}

public class MealSelectionVM
{
    public Flight Flight { get; set; } = null!;
    public List<Seat> SelectedSeats { get; set; } = [];
    public List<Meal> Meals { get; set; } = [];
    public int Pax { get; set; }
    public string SelectedSeatIds { get; set; } = "";
    public List<PassengerBookingInputVM> Passengers { get; set; } = [];
}

public class PassengerBookingInputVM
{
    [Required, StringLength(100)]
    public string Name { get; set; } = "";
    [Required]
    public string Gender { get; set; } = "";
    [Required, StringLength(30)]
    [RegularExpression(@"^[A-Za-z]\d{8}$", ErrorMessage = "Format: 1 letter followed by 8 digits (e.g. A12345678)")]
    public string PassportNumber { get; set; } = "";
    [Required, DataType(DataType.Date)]
    [FutureDate(ErrorMessage = "Passport expiry date must be later than today.")]
    public DateTime? PassportExpiryDate { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Choose a seat.")]
    public int SeatId { get; set; }
    public int? MealId { get; set; }
}

public class InputPassengerDetailsVM
{
    public Flight Flight { get; set; } = null!;
    public int Pax { get; set; }
    public List<Seat> Seats { get; set; } = [];
    public List<Meal> Meals { get; set; } = [];
    public List<PassengerBookingInputVM> Passengers { get; set; } = [];
}

public class CheckoutPassengerVM
{
    public int PassengerIndex { get; set; }
    public string Name { get; set; } = "";
    public string Gender { get; set; } = "Male";
    public string PassportNumber { get; set; } = "";
    public DateTime PassportExpiryDate { get; set; }
    public int SeatId { get; set; }
    public string SeatNumber { get; set; } = "";
    public int? MealId { get; set; }
    public string MealName { get; set; } = "No In-Flight Meal";
    public decimal MealPrice { get; set; }
    public decimal FlightFare { get; set; }
    public decimal Subtotal => FlightFare + MealPrice;
}

public class CheckoutVM
{
    public Flight Flight { get; set; } = null!;
    public int Pax { get; set; }
    public string SelectedSeatIds { get; set; } = "";
    public int? SelectedMealId { get; set; }
    public Meal? SelectedMeal { get; set; }
    public List<CheckoutPassengerVM> Passengers { get; set; } = [];
    public decimal TotalFlightFare => Passengers.Sum(p => p.FlightFare);
    public decimal TotalMealFare => Passengers.Sum(p => p.MealPrice);
    public decimal GrandTotal => Passengers.Sum(p => p.Subtotal);
}

public class PaymentVM
{
    public int FlightId { get; set; }
    public string FlightNumber { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public string RouteSummary { get; set; } = "";
    public DateTime DepartureTime { get; set; }
    public DateTime ArrivalTime { get; set; }
    public int Pax { get; set; }
    public string SelectedSeatIds { get; set; } = "";
    public int? SelectedMealId { get; set; }
    public string SelectedMealName { get; set; } = "No In-Flight Meal";
    public decimal TotalFlightFare { get; set; }
    public decimal TotalMealFare { get; set; }
    public decimal GrandTotal { get; set; }
    public List<Voucher> AvailableVouchers { get; set; } = [];
    public List<CheckoutPassengerVM> Passengers { get; set; } = [];
}

public class BookingConfirmationVM
{
    public Booking Booking { get; set; } = null!;
    public Payment Payment { get; set; } = null!;
    public List<BookingPassenger> Passengers { get; set; } = [];
}

public class AdminChatThreadVM
{
    public int MemberId { get; set; }
    public string MemberName { get; set; }
    public string MemberEmail { get; set; }
    public string? PhotoURL { get; set; }
    public string LastMessage { get; set; }
    public DateTime LastSentAt { get; set; }
    public bool LastFromAdmin { get; set; }
}

public class AdminQueriesVM
{
    public List<AdminChatThreadVM> Threads { get; set; } = [];
    public int? SelectedMemberId { get; set; }
    public Member SelectedMember { get; set; }
    public List<ChatMessage> Messages { get; set; } = [];
}

public class MemberRewardsVM
{
    public Member Member { get; set; } = null!;
    public int CurrentPoints { get; set; }
    public List<Voucher> ActiveVouchers { get; set; } = [];
    public List<Voucher> UsedVouchers { get; set; } = [];
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public sealed class FutureDateAttribute : ValidationAttribute
{
    public FutureDateAttribute()
    {
        ErrorMessage = "The {0} must be later than today.";
    }

    public override bool IsValid(object? value)
    {
        if (value is null) return true;

        var today = DateOnly.FromDateTime(DateTime.Today);
        return value switch
        {
            DateOnly d => d > today,
            DateTime dt => dt.Date > DateTime.Today,
            _ => false
        };
    }
}
