using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace AirlineSystem.Controllers;

public class HomeController(DB db,
                               Helper hp) : Controller
{
    // GET: Home/Index
    public IActionResult Index()
    {
        if (User.IsInRole("Admin"))
            return RedirectToAction("AdminFlightTable", "Admin");

        return View(CreateFlightSearchVM());
    }

    [HttpGet]
    public IActionResult SearchFlights(FlightSearchVM vm)
    {
        ValidateFlightSearch(vm);
        if (!ModelState.IsValid)
        {
            PopulateFlightSearchLists(vm);
            return View("Index", vm);
        }

        var travelDate = vm.TravelDate!.Value.ToDateTime(TimeOnly.MinValue).Date;
        var flights = db.Flights
            .Include(f => f.DepartureAirport).ThenInclude(a => a.Country)
            .Include(f => f.ArrivalAirport).ThenInclude(a => a.Country)
            .Include(f => f.FlightCompany)
            .Where(f => f.DepartureAirportId == vm.DepartureAirportId
                     && f.ArrivalAirportId == vm.DestinationAirportId
                     && f.DepartureTime.Date == travelDate
                     && f.Seats.Count(s => !s.BookingPassengers.Any(bp => bp.Booking.BookingStatus != "Cancelled")) >= vm.Pax)
            .OrderBy(f => f.DepartureTime)
            .ToList();

        return View("FlightResult", new FlightSearchResultVM { Search = vm, Flights = flights });
    }

    // GET: Home/Both
    // TODO
    [Authorize]
    public IActionResult Both()
    {
        return View();
    }

    // GET: Home/Orders
    [Authorize(Roles = "Member")]
    public IActionResult Orders(string? searchReference, string? statusFilter, string? sortBy, string? sortDirection, int page = 1)
    {
        var memberIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(memberIdStr, out var memberId))
            return RedirectToAction("Login", "Account");

        var vm = hp.BuildBookingListVM(
            db.Bookings.Where(b => b.MemberId == memberId),
            searchReference,
            statusFilter,
            sortBy,
            sortDirection,
            page,
            isAdmin: false,
            pageSize: 10);

        return Request.IsAjax()
            ? PartialView("_BookingListResults", vm)
            : View(vm);
    }

    [Authorize(Roles = "Member")]
    public IActionResult BookingDetails(int bookingId)
    {
        var memberIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(memberIdStr, out var memberId))
            return RedirectToAction("Login", "Account");

        var booking = GetMemberBookingDetails(bookingId, memberId);
        if (booking is null)
            return NotFound();

        return View(booking);
    }

    [HttpGet]
    [Authorize(Roles = "Member,Admin")]
    public IActionResult DownloadReceipt(int bookingId)
    {
        Booking? booking;
        if (User.IsInRole("Admin"))
        {
            booking = GetBookingDetailsQuery().FirstOrDefault(b => b.BookingId == bookingId);
        }
        else
        {
            var memberIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!int.TryParse(memberIdStr, out var memberId))
                return RedirectToAction("Login", "Account");
            booking = GetMemberBookingDetails(bookingId, memberId);
        }

        if (booking is null)
            return NotFound();

        var pdfBytes = hp.GenerateBookingReceiptPdf(booking);
        return File(pdfBytes, "application/pdf", $"DreamJet-Receipt-{booking.BookingReference}.pdf");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Member")]
    public async Task<IActionResult> EmailReceipt(int bookingId, string? recipientEmail, bool returnToDetails = false)
    {
        var memberIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(memberIdStr, out var memberId))
            return RedirectToAction("Login", "Account");

        var booking = GetMemberBookingDetails(bookingId, memberId);
        if (booking is null)
            return NotFound();

        var targetEmail = string.IsNullOrWhiteSpace(recipientEmail)
            ? booking.Member?.Email ?? User.Identity?.Name ?? ""
            : recipientEmail.Trim();

        if (!System.Net.Mail.MailAddress.TryCreate(targetEmail, out _))
        {
            TempData["Error"] = "Please enter a valid email address.";
            return RedirectToAction(returnToDetails ? nameof(BookingDetails) : nameof(BookingConfirmation), new { bookingId });
        }

        var pdfBytes = hp.GenerateBookingReceiptPdf(booking);
        var (ok, error) = await hp.SendBookingReceiptEmailAsync(booking, targetEmail, pdfBytes);

        if (ok)
            TempData["Info"] = $"Receipt for booking #{booking.BookingReference} has been sent to {targetEmail}!";
        else
            TempData["Error"] = error ?? "Unable to send receipt email right now.";

        return RedirectToAction(returnToDetails ? nameof(BookingDetails) : nameof(BookingConfirmation), new { bookingId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Member")]
    public IActionResult CancelBooking(int bookingId)
    {
        var memberIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(memberIdStr, out var memberId))
            return RedirectToAction("Login", "Account");

        var booking = db.Bookings
            .Include(b => b.BookingPassengers)
            .FirstOrDefault(b => b.BookingId == bookingId && b.MemberId == memberId);

        if (booking is null)
            return NotFound();

        if (booking.BookingStatus == "Cancelled")
        {
            TempData["Info"] = $"Booking {booking.BookingReference} is already cancelled.";
            return RedirectToAction(nameof(Orders));
        }

        booking.BookingStatus = "Cancelled";
        var seatIds = booking.BookingPassengers.Select(bp => bp.SeatId).Distinct().ToList();
        var seatsStillInUse = db.BookingPassengers
            .Where(bp => seatIds.Contains(bp.SeatId)
                && bp.BookingId != booking.BookingId
                && bp.Booking.BookingStatus != "Cancelled")
            .Select(bp => bp.SeatId)
            .Distinct()
            .ToHashSet();

        var seats = db.Seats.Where(s => seatIds.Contains(s.SeatId)).ToList();
        foreach (var seat in seats)
            seat.SeatAvailability = !seatsStillInUse.Contains(seat.SeatId);

        db.SaveChanges();
        TempData["Info"] = $"Booking {booking.BookingReference} has been cancelled.";
        return RedirectToAction(nameof(Orders));
    }

    [Authorize(Roles = "Admin")]
    public IActionResult CreateFlight()
    {
        PopulateFlightLists();
        var today = DateTime.Today;
        return View(new CreateFlightVM
        {
            DepartureTime = today,
            ArrivalTime = today.AddHours(2)
        });
    }

    [Authorize(Roles = "Admin")]
    public IActionResult AddAirport()
    {
        PopulateAirportCountries();
        return View("~/Views/Admin/AddAirport.cshtml", new Airport());
    }

    [Authorize(Roles = "Admin")]
    public IActionResult AirportsList()
    {
        var airports = db.Airports
            .AsNoTracking()
            .Include(airport => airport.Country)
            .OrderBy(airport => airport.Country!.CountryName)
            .ThenBy(airport => airport.AirportName)
            .ToList();

        return View("~/Views/Admin/Airports.cshtml", airports);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public IActionResult AddAirport(Airport airport)
    {
        Console.WriteLine("========== ADD AIRPORT ==========");
        Console.WriteLine("Airport Name: " + airport.AirportName);
        Console.WriteLine("Country ID: " + airport.CountryId);

        var airportName = airport.AirportName?.Trim();

        if (string.IsNullOrWhiteSpace(airportName))
            ModelState.AddModelError(nameof(airport.AirportName),
                "Airport name is required.");

        if (!db.Countries.Any(c => c.CountryId == airport.CountryId))
            ModelState.AddModelError(nameof(airport.CountryId),
                "Please select a valid country.");

        if (ModelState.IsValid)
        {
            db.Airports.Add(new Airport
            {
                AirportName = airportName!,
                CountryId = airport.CountryId
            });

            db.SaveChanges();

            Console.WriteLine("AIRPORT INSERTED SUCCESSFULLY");

            TempData["Info"] = "New airport added successfully.";
            return RedirectToAction(nameof(AddAirport));
        }

        Console.WriteLine("AIRPORT NOT INSERTED");

        PopulateAirportCountries();
        return View("~/Views/Admin/AddAirport.cshtml", airport);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public IActionResult CreateFlight(CreateFlightVM vm)
    {
        if (vm.DepartureTime.Date < DateTime.Today)
            ModelState.AddModelError(nameof(vm.DepartureTime), "Departure time cannot be before today.");

        if (vm.ArrivalTime.Date < DateTime.Today)
            ModelState.AddModelError(nameof(vm.ArrivalTime), "Arrival time cannot be before today.");

        if (vm.DepartureAirportId == vm.ArrivalAirportId)
            ModelState.AddModelError("ArrivalAirportId", "Destination airport must be different from the departure airport.");

        if (vm.ArrivalTime <= vm.DepartureTime)
            ModelState.AddModelError("ArrivalTime", "Arrival time must be after departure time.");

        if (vm.DepartureAirportId > 0 && !db.Airports.Any(a => a.AirportId == vm.DepartureAirportId))
            ModelState.AddModelError("DepartureAirportId", "The selected departure airport does not exist.");

        if (vm.ArrivalAirportId > 0 && !db.Airports.Any(a => a.AirportId == vm.ArrivalAirportId))
            ModelState.AddModelError("ArrivalAirportId", "The selected destination airport does not exist.");

        if (vm.DepartureAirportId > 0 && vm.ArrivalAirportId > 0 &&
            vm.DepartureAirportId != vm.ArrivalAirportId &&
            db.Airports.Where(a => a.AirportId == vm.DepartureAirportId || a.AirportId == vm.ArrivalAirportId)
                .Select(a => a.CountryId)
                .Distinct()
                .Count() == 1)
        {
            ModelState.AddModelError("ArrivalAirportId", "Departure airport and Destination airport cannot be in the same country.");
        }

        if (vm.FlightCompanyId > 0 && !db.FlightCompanies.Any(c => c.FlightCompanyId == vm.FlightCompanyId))
            ModelState.AddModelError("FlightCompanyId", "The selected flight company does not exist.");

        if (ModelState.IsValid)
        {
            var flight = new Flight
            {
                // Save a temporary value so the database can assign a non-reusable FlightId.
                // The final customer-facing Flight Number is derived from that ID below.
                FlightNumber = $"PENDING-{Guid.NewGuid():N}",
                FlightCompanyId = vm.FlightCompanyId,
                DepartureAirportId = vm.DepartureAirportId,
                ArrivalAirportId = vm.ArrivalAirportId,
                DepartureTime = vm.DepartureTime,
                ArrivalTime = vm.ArrivalTime,
                BasePrice = vm.BasePrice
            };
            db.Flights.Add(flight);
            db.SaveChanges();

            flight.FlightNumber = $"DJ{flight.FlightId:D3}";
            db.SaveChanges();
            EnsureFlightSeats(flight.FlightId);

            TempData["Info"] = "Flight created successfully.";
            return RedirectToAction("AdminFlightTable", "Admin");
        }

        PopulateFlightLists();
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public IActionResult BulkFlights(CreateFlightVM vm)
    {
        var rows = (vm.BatchRows ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(row => !string.IsNullOrWhiteSpace(row))
            .ToList();
        var errors = new List<string>();
        var operations = new List<BatchFlightOperation>();

        if (rows.Count == 0)
            errors.Add("Enter at least one batch row.");

        var airportIds = db.Airports.Select(a => a.AirportId).ToHashSet();
        var companyIds = db.FlightCompanies.Select(c => c.FlightCompanyId).ToHashSet();
        var flights = db.Flights.ToDictionary(f => f.FlightId);

        for (var index = 0; index < rows.Count; index++)
        {
            var rowNumber = index + 1;
            var columns = rows[index].Split(',', StringSplitOptions.TrimEntries);

            if (index == 0 && columns[0].Equals("Action", StringComparison.OrdinalIgnoreCase))
                continue;

            if (columns.Length != 8)
            {
                errors.Add($"Row {rowNumber}: expected 8 comma-separated columns.");
                continue;
            }

            var action = columns[0].ToUpperInvariant();
            if (action is not ("INSERT" or "UPDATE" or "DELETE"))
            {
                errors.Add($"Row {rowNumber}: action must be INSERT, UPDATE, or DELETE.");
                continue;
            }

            var hasFlightId = int.TryParse(columns[1], out var flightId) && flightId > 0;

            if (action == "DELETE")
            {
                if (!hasFlightId)
                {
                    errors.Add($"Row {rowNumber}: a valid FlightId is required for DELETE.");
                    continue;
                }

                if (!flights.ContainsKey(flightId))
                    errors.Add($"Row {rowNumber}: flight ID {flightId} does not exist.");
                else
                    operations.Add(new BatchFlightOperation(action, flightId, null));
                continue;
            }

            if (action == "UPDATE" && !hasFlightId)
            {
                errors.Add($"Row {rowNumber}: a valid FlightId is required for UPDATE.");
                continue;
            }

            if (action == "UPDATE" && !flights.ContainsKey(flightId))
            {
                errors.Add($"Row {rowNumber}: flight ID {flightId} does not exist.");
                continue;
            }

            if (!int.TryParse(columns[2], out var companyId) || !companyIds.Contains(companyId) ||
                !int.TryParse(columns[3], out var departureAirportId) || !airportIds.Contains(departureAirportId) ||
                !int.TryParse(columns[4], out var arrivalAirportId) || !airportIds.Contains(arrivalAirportId) ||
                !DateTime.TryParse(columns[5], CultureInfo.InvariantCulture, DateTimeStyles.None, out var departureTime) ||
                !DateTime.TryParse(columns[6], CultureInfo.InvariantCulture, DateTimeStyles.None, out var arrivalTime) ||
                !decimal.TryParse(columns[7], CultureInfo.InvariantCulture, out var basePrice) ||
                basePrice <= 0 || departureAirportId == arrivalAirportId || arrivalTime <= departureTime)
            {
                errors.Add($"Row {rowNumber}: check the flight details, IDs, times, and price.");
                continue;
            }

            operations.Add(new BatchFlightOperation(action, flightId, new Flight
            {
                // Flight numbers are assigned after the database generates the FlightId.
                FlightNumber = $"PENDING-{Guid.NewGuid():N}",
                FlightCompanyId = companyId,
                DepartureAirportId = departureAirportId,
                ArrivalAirportId = arrivalAirportId,
                DepartureTime = departureTime,
                ArrivalTime = arrivalTime,
                BasePrice = basePrice
            }));
        }

        if (errors.Count > 0)
        {
            ViewBag.BulkErrors = errors;
            PopulateFlightLists();
            return View("CreateFlight", vm);
        }

        using var transaction = db.Database.BeginTransaction();
        foreach (var operation in operations)
        {
            if (operation.Action == "INSERT")
            {
                db.Flights.Add(operation.Flight!);
                continue;
            }

            if (operation.Action == "UPDATE")
            {
                var flight = flights[operation.FlightId];
                var replacement = operation.Flight!;
                flight.FlightCompanyId = replacement.FlightCompanyId;
                flight.DepartureAirportId = replacement.DepartureAirportId;
                flight.ArrivalAirportId = replacement.ArrivalAirportId;
                flight.DepartureTime = replacement.DepartureTime;
                flight.ArrivalTime = replacement.ArrivalTime;
                flight.BasePrice = replacement.BasePrice;
                continue;
            }

            var bookingIds = db.Bookings.Where(b => b.FlightId == operation.FlightId).Select(b => b.BookingId).ToList();
            var seatIds = db.Seats.Where(s => s.FlightId == operation.FlightId).Select(s => s.SeatId).ToList();
            db.BookingPassengers.RemoveRange(db.BookingPassengers.Where(bp => bookingIds.Contains(bp.BookingId) || seatIds.Contains(bp.SeatId)));
            db.Payments.RemoveRange(db.Payments.Where(p => bookingIds.Contains(p.BookingId)));
            db.Bookings.RemoveRange(db.Bookings.Where(b => b.FlightId == operation.FlightId));
            db.Seats.RemoveRange(db.Seats.Where(s => s.FlightId == operation.FlightId));
            db.Flights.Remove(flights[operation.FlightId]);
        }

        db.SaveChanges();
        foreach (var operation in operations.Where(o => o.Action == "INSERT"))
        {
            var flight = operation.Flight!;
            flight.FlightNumber = $"DJ{flight.FlightId:D3}";
            EnsureFlightSeats(flight.FlightId);
        }
        db.SaveChanges();
        transaction.Commit();

        TempData["Info"] = $"Applied {operations.Count} batch flight operation(s).";
        return RedirectToAction(nameof(CreateFlight));
    }

    [Authorize(Roles = "Member")]
    public IActionResult SelectSeat(int flightId, int pax)
    {
        var flight = db.Flights
            .Include(f => f.FlightCompany)
            .Include(f => f.DepartureAirport)
            .Include(f => f.ArrivalAirport)
            .FirstOrDefault(f => f.FlightId == flightId);

        if (flight is null)
            return NotFound();

        if (pax is < 1 or > 9)
            return BadRequest("The number of passengers must be between 1 and 9.");

        EnsureFlightSeats(flightId);

        var seats = db.Seats.AsNoTracking().Where(s => s.FlightId == flightId)
            .OrderBy(s => s.SeatNumber).ToList();
        var occupiedSeatIds = GetOccupiedSeatIds(flightId);
        foreach (var seat in seats)
            seat.SeatAvailability = !occupiedSeatIds.Contains(seat.SeatId);

        return View(new SelectSeatVM
        {
            Flight = flight,
            Pax = pax,
            Seats = seats
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Member")]
    public IActionResult SelectMeals(int flightId, int pax, string selectedSeatIds)
    {
        var selectedIds = selectedSeatIds?.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(id => int.TryParse(id, out var seatId) ? seatId : 0)
            .Where(seatId => seatId > 0).Distinct().ToList() ?? [];
        var flight = db.Flights.Include(f => f.FlightCompany).Include(f => f.DepartureAirport)
            .Include(f => f.ArrivalAirport).FirstOrDefault(f => f.FlightId == flightId);
        var seats = db.Seats.Where(s => selectedIds.Contains(s.SeatId) && s.FlightId == flightId)
            .OrderBy(s => s.SeatNumber).ToList();
        var occupiedSeatIds = GetOccupiedSeatIds(flightId, selectedIds);

        if (flight is null || pax is < 1 or > 9 || seats.Count != pax || seats.Any(s => occupiedSeatIds.Contains(s.SeatId)))
            return BadRequest("Select exactly the requested number of available seats.");

        var passengers = GetPassengerDetails();
        if (passengers.Count != pax)
            return RedirectToAction(nameof(InputPassengerDetails), new { flightId, pax });
        for (var i = 0; i < pax; i++) passengers[i].SeatId = selectedIds[i];
        SavePassengerDetails(passengers);

        var vm = new MealSelectionVM
        {
            Flight = flight,
            SelectedSeats = seats,
            Meals = db.Meals.OrderBy(m => m.MealName).ToList(),
            Pax = pax,
            SelectedSeatIds = selectedSeatIds,
            Passengers = passengers
        };

        if (Request.Headers["X-Requested-With"] == "XMLHttpRequest" || Request.Headers.ContainsKey("X-Requested-With"))
            return PartialView("SelectMeal", vm);

        return View("SelectMeal", vm);
    }

    [HttpGet]
    [Authorize(Roles = "Member")]
    public IActionResult SelectMeal(int flightId, int pax, string selectedSeatIds)
    {
        return SelectMeals(flightId, pax, selectedSeatIds);
    }

    [HttpPost]
    [Authorize(Roles = "Member")]
    public IActionResult Checkout(int flightId, int pax, string selectedSeatIds, int? selectedMealId)
    {
        var selectedIds = selectedSeatIds?.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(id => int.TryParse(id, out var seatId) ? seatId : 0)
            .Where(seatId => seatId > 0).Distinct().ToList() ?? [];

        var flight = db.Flights
            .Include(f => f.FlightCompany)
            .Include(f => f.DepartureAirport)
            .Include(f => f.ArrivalAirport)
            .FirstOrDefault(f => f.FlightId == flightId);

        var seats = db.Seats.Where(s => selectedIds.Contains(s.SeatId) && s.FlightId == flightId)
            .OrderBy(s => s.SeatNumber).ToList();
        var occupiedSeatIds = GetOccupiedSeatIds(flightId, selectedIds);

        if (flight is null || pax is < 1 or > 9 || seats.Count != pax || seats.Any(s => occupiedSeatIds.Contains(s.SeatId)))
            return RedirectToAction("Index");

        Meal? selectedMeal = null;
        if (selectedMealId.HasValue && selectedMealId.Value > 0)
        {
            selectedMeal = db.Meals.Find(selectedMealId.Value);
        }

        var memberIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        int.TryParse(memberIdStr, out var memberId);
        var member = db.Members.Find(memberId);

        var savedPassengerDetails = GetPassengerDetails();
        var passengers = savedPassengerDetails.Count == pax && TryCreatePassengers(flight, pax, savedPassengerDetails, out var enteredPassengers, out _)
            ? enteredPassengers! : GeneratePassengers(member, seats, selectedMeal, flight.BasePrice);

        var vm = new CheckoutVM
        {
            Flight = flight,
            Pax = pax,
            SelectedSeatIds = selectedSeatIds,
            SelectedMealId = selectedMealId,
            SelectedMeal = selectedMeal,
            Passengers = passengers
        };

        return View(vm);
    }

    [HttpPost]
    [Authorize(Roles = "Member")]
    public IActionResult Payment(int flightId, int pax, string selectedSeatIds, int? selectedMealId)
    {
        var selectedIds = selectedSeatIds?.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(id => int.TryParse(id, out var seatId) ? seatId : 0)
            .Where(seatId => seatId > 0).Distinct().ToList() ?? [];

        var flight = db.Flights
            .Include(f => f.FlightCompany)
            .Include(f => f.DepartureAirport)
            .Include(f => f.ArrivalAirport)
            .FirstOrDefault(f => f.FlightId == flightId);

        var seats = db.Seats.Where(s => selectedIds.Contains(s.SeatId) && s.FlightId == flightId)
            .OrderBy(s => s.SeatNumber).ToList();
        var occupiedSeatIds = GetOccupiedSeatIds(flightId, selectedIds);

        if (flight is null || pax is < 1 or > 9 || seats.Count != pax || seats.Any(s => occupiedSeatIds.Contains(s.SeatId)))
            return RedirectToAction("Index");

        Meal? selectedMeal = null;
        if (selectedMealId.HasValue && selectedMealId.Value > 0)
        {
            selectedMeal = db.Meals.Find(selectedMealId.Value);
        }

        var memberIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        int.TryParse(memberIdStr, out var memberId);
        var member = db.Members.Find(memberId);

        var savedPassengerDetails = GetPassengerDetails();
        var passengers = savedPassengerDetails.Count == pax && TryCreatePassengers(flight, pax, savedPassengerDetails, out var enteredPassengers, out _)
            ? enteredPassengers! : GeneratePassengers(member, seats, selectedMeal, flight.BasePrice);
        var totalFlightFare = passengers.Sum(p => p.FlightFare);
        var totalMealFare = passengers.Sum(p => p.MealPrice);
        var grandTotal = totalFlightFare + totalMealFare;

        var vm = new PaymentVM
        {
            FlightId = flight.FlightId,
            FlightNumber = flight.FlightNumber,
            CompanyName = flight.FlightCompany.CompanyName,
            RouteSummary = $"{flight.DepartureAirport.AirportName} → {flight.ArrivalAirport.AirportName}",
            DepartureTime = flight.DepartureTime,
            ArrivalTime = flight.ArrivalTime,
            Pax = pax,
            SelectedSeatIds = selectedSeatIds,
            SelectedMealId = selectedMealId,
            SelectedMealName = savedPassengerDetails.Count == pax ? "Individual selections" : (selectedMeal != null ? $"{selectedMeal.MealName} (+RM {selectedMeal.Price:N2})" : "No In-Flight Meal"),
            TotalFlightFare = totalFlightFare,
            TotalMealFare = totalMealFare,
            GrandTotal = grandTotal,
            AvailableVouchers = member == null ? [] : db.Vouchers
                .Where(v => v.MemberId == member.Id && !v.IsUsed)
                .OrderBy(v => v.DiscountAmount)
                .ToList(),
            Passengers = passengers
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Member")]
    public IActionResult ProcessPayment(int flightId, int pax, string selectedSeatIds, int? selectedMealId, decimal grandTotal, int? voucherId)
    {
        var memberIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(memberIdStr, out var memberId))
            return RedirectToAction("Login", "Account");

        var selectedIds = selectedSeatIds?.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(id => int.TryParse(id, out var seatId) ? seatId : 0)
            .Where(seatId => seatId > 0).Distinct().ToList() ?? [];

        var flight = db.Flights.Find(flightId);
        var seats = db.Seats.Where(s => selectedIds.Contains(s.SeatId) && s.FlightId == flightId).ToList();
        var occupiedSeatIds = GetOccupiedSeatIds(flightId, selectedIds);

        if (flight is null || pax is < 1 or > 9 || seats.Count != pax || seats.Any(s => occupiedSeatIds.Contains(s.SeatId)))
        {
            TempData["Info"] = "Unable to process booking. Seats or flight may no longer be available.";
            return RedirectToAction("Index");
        }

        Meal? selectedMeal = null;
        if (selectedMealId.HasValue && selectedMealId.Value > 0)
        {
            selectedMeal = db.Meals.Find(selectedMealId.Value);
        }

        var member = db.Members.Find(memberId);
        var savedPassengerDetails = GetPassengerDetails();
        var passengers = savedPassengerDetails.Count == pax && TryCreatePassengers(flight, pax, savedPassengerDetails, out var enteredPassengers, out _)
            ? enteredPassengers! : GeneratePassengers(member, seats, selectedMeal, flight.BasePrice);
        grandTotal = passengers.Sum(p => p.Subtotal);

        Voucher? voucher = null;
        if (voucherId.HasValue && voucherId.Value > 0)
        {
            voucher = db.Vouchers.FirstOrDefault(v => v.VoucherId == voucherId.Value && v.MemberId == memberId && !v.IsUsed);
            if (voucher == null)
            {
                TempData["Error"] = "That voucher is no longer available. Please select an active voucher and try again.";
                return RedirectToAction("Rewards", "Member");
            }
        }
        var payableAmount = Math.Max(0m, grandTotal - (voucher?.DiscountAmount ?? 0m));

        // 1. Create Booking
        var booking = new Booking
        {
            BookingReference = "DJ" + Random.Shared.Next(1000, 9999),
            MemberId = memberId,
            FlightId = flightId,
            BookingDate = DateTime.Now,
            BookingStatus = "Confirmed"
        };
        db.Bookings.Add(booking);
        db.SaveChanges();

        // 2. Add Passengers & BookingPassengers, and update SeatAvailability
        foreach (var p in passengers)
        {
            var passenger = new Passenger
            {
                MemberId = memberId,
                Name = p.Name,
                Gender = p.Gender,
                PassportNumber = p.PassportNumber,
                PassportExpiryDate = p.PassportExpiryDate == default ? DateTime.Now.AddYears(5) : p.PassportExpiryDate,
                NationalityCountryId = 1 // Default to Malaysia
            };
            db.Passengers.Add(passenger);
            db.SaveChanges();

            var bp = new BookingPassenger
            {
                BookingId = booking.BookingId,
                PassengerId = passenger.PassengerId,
                SeatId = p.SeatId,
                MealId = (p.MealId.HasValue && p.MealId.Value > 0) ? p.MealId.Value : null,
                PassengerFare = p.Subtotal
            };
            db.BookingPassengers.Add(bp);

            var s = db.Seats.Find(p.SeatId);
            if (s != null)
            {
                s.SeatAvailability = false;
            }
        }

        // 3. Charge only the amount remaining after the voucher.
        string stripePaymentMethod = payableAmount == 0m ? "Voucher (fully covered)" : "Stripe (Test Card •••• 4242)";
        if (payableAmount > 0m)
        {
            try
            {
                var config = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
                var secretKey = config["Stripe:SecretKey"];
                if (string.IsNullOrWhiteSpace(secretKey))
                {
                    secretKey = "sk_test_51UfImQFo1FnFY9dfD6nbNkTBVhOLd0vtd9UYkd3L5NMFGKsTl3JbmoPy1Uocg9F8nbugGrg8sfVdDx9AGXEiCWy000eOlV3zsi";
                }
                Stripe.StripeConfiguration.ApiKey = secretKey;

                var intentOptions = new Stripe.PaymentIntentCreateOptions
                {
                    Amount = (long)(payableAmount * 100), // Stripe expects amount in cents
                    Currency = "myr",
                    PaymentMethod = "pm_card_visa", // Official Stripe test card PaymentMethod
                    Confirm = true,
                    AutomaticPaymentMethods = new Stripe.PaymentIntentAutomaticPaymentMethodsOptions
                    {
                        Enabled = true,
                        AllowRedirects = "never"
                    },
                    Description = $"DreaméJet Flight Booking #{booking.BookingReference} - {flight.FlightNumber}",
                    Metadata = new Dictionary<string, string>
                    {
                        { "BookingReference", booking.BookingReference },
                        { "MemberId", memberId.ToString() },
                        { "FlightId", flight.FlightId.ToString() },
                        { "Passengers", pax.ToString() }
                    }
                };

                var intentService = new Stripe.PaymentIntentService();
                var intent = intentService.Create(intentOptions);
                stripePaymentMethod = $"Stripe ({intent.Id})";
            }
            catch (Exception ex)
            {
                stripePaymentMethod = $"Stripe (Simulated - {ex.Message.Substring(0, Math.Min(30, ex.Message.Length))})";
            }
        }

        // 4. Create Payment record in Database
        var payment = new Payment
        {
            BookingId = booking.BookingId,
            Amount = payableAmount,
            PaymentMethod = stripePaymentMethod,
            PaymentDate = DateTime.Now
        };
        db.Payments.Add(payment);

        if (voucher != null)
        {
            voucher.IsUsed = true;
            voucher.UsedDate = DateTime.Now;
        }

        // 5. Award Reward Points (RM 1 paid = 1 point, rounded down)
        int earnedPoints = (int)Math.Floor(payableAmount);
        if (member != null && earnedPoints > 0)
        {
            member.RewardPoints += earnedPoints;
        }

        db.SaveChanges();

        TempData["Info"] = $"Booking #{booking.BookingReference} confirmed successfully! You earned {earnedPoints} reward points!";
        TempData["EarnedPoints"] = earnedPoints;
        return RedirectToAction(nameof(BookingConfirmation), new { bookingId = booking.BookingId });
    }

    [Authorize(Roles = "Member")]
    public IActionResult InputPassengerDetails(int flightId, int pax)
    {
        var flight = GetFlight(flightId);
        if (flight is null || pax is < 1 or > 9) return RedirectToAction(nameof(Index));
        EnsureFlightSeats(flightId);

        if (db.Seats.Count(s => s.FlightId == flightId
            && !s.BookingPassengers.Any(bp => bp.Booking.BookingStatus != "Cancelled")) < pax)
        {
            TempData["Info"] = "This flight no longer has enough available seats for every passenger.";
            return RedirectToAction(nameof(Index));
        }

        var memberId = int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;
        var member = db.Members.Find(memberId);
        var passengers = Enumerable.Range(0, pax).Select(index => new PassengerBookingInputVM
        {
            Name = index == 0 ? member?.Name ?? "" : "",
            PassportNumber = index == 0 ? member?.PassportNo ?? "" : "",
            Gender = "",
            PassportExpiryDate = index == 0
                ? member?.PassportExpiry?.ToDateTime(TimeOnly.MinValue)
                : null
        }).ToList();

        return View(new InputPassengerDetailsVM
        {
            Flight = flight, Pax = pax, Passengers = passengers
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Member")]
    public IActionResult InputPassengerDetails(int flightId, int pax, List<PassengerBookingInputVM> passengers)
    {
        var flight = GetFlight(flightId);
        string? error = null;
        if (flight is null || !ValidatePassengerDetails(pax, passengers, out error))
        {
            ModelState.AddModelError("", error ?? "Please complete every passenger's details.");
            return View(new InputPassengerDetailsVM { Flight = flight ?? new Flight(), Pax = pax, Passengers = passengers ?? [] });
        }
        SavePassengerDetails(passengers);
        return RedirectToAction(nameof(SelectSeat), new { flightId, pax });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Member")]
    public IActionResult CheckoutPassengerDetails(int flightId, int pax, string selectedSeatIds, int?[] selectedMealIds)
    {
        var flight = GetFlight(flightId);
        var passengers = GetPassengerDetails();
        if (flight is null || passengers.Count != pax || selectedMealIds.Length != pax)
            return RedirectToAction(nameof(InputPassengerDetails), new { flightId, pax });
        for (var i = 0; i < pax; i++) passengers[i].MealId = selectedMealIds[i];
        if (!TryCreatePassengers(flight, pax, passengers, out var selected, out _))
            return RedirectToAction(nameof(InputPassengerDetails), new { flightId, pax });
        SavePassengerDetails(passengers);
        return View("Checkout", new CheckoutVM { Flight = flight, Pax = pax, SelectedSeatIds = selectedSeatIds, SelectedMealId = 0, Passengers = selected! });
    }

    [Authorize(Roles = "Member")]
    public IActionResult BookingConfirmation(int bookingId)
    {
        var memberIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(memberIdStr, out var memberId))
            return RedirectToAction("Login", "Account");

        var booking = GetMemberBookingDetails(bookingId, memberId);
        if (booking is null)
            return NotFound();

        return View(booking);
    }

    // GET: Home/Contact
    public IActionResult Contact()
    {
        return View();
    }

    private IQueryable<Booking> GetBookingDetailsQuery() => db.Bookings
        .AsNoTracking()
        .Include(b => b.Member)
        .Include(b => b.Flight).ThenInclude(f => f.FlightCompany)
        .Include(b => b.Flight).ThenInclude(f => f.DepartureAirport)
        .Include(b => b.Flight).ThenInclude(f => f.ArrivalAirport)
        .Include(b => b.BookingPassengers).ThenInclude(bp => bp.Seat)
        .Include(b => b.BookingPassengers).ThenInclude(bp => bp.Passenger).ThenInclude(p => p.Nationality)
        .Include(b => b.BookingPassengers).ThenInclude(bp => bp.Meal)
        .Include(b => b.Payment);

    private Booking? GetMemberBookingDetails(int bookingId, int memberId) =>
        GetBookingDetailsQuery().FirstOrDefault(b => b.BookingId == bookingId && b.MemberId == memberId);

    private Flight? GetFlight(int flightId) => db.Flights
        .Include(f => f.FlightCompany).Include(f => f.DepartureAirport).Include(f => f.ArrivalAirport)
        .FirstOrDefault(f => f.FlightId == flightId);

    private void SavePassengerDetails(List<PassengerBookingInputVM> passengers) =>
        TempData["PassengerDetails"] = System.Text.Json.JsonSerializer.Serialize(passengers);

    private List<PassengerBookingInputVM> GetPassengerDetails()
    {
        if (TempData["PassengerDetails"] is not string json) return [];
        TempData.Keep("PassengerDetails");
        return System.Text.Json.JsonSerializer.Deserialize<List<PassengerBookingInputVM>>(json) ?? [];
    }

    private static bool ValidatePassengerDetails(int pax, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] List<PassengerBookingInputVM>? passengers, out string? error)
    {
        error = null;
        if (pax is < 1 or > 9 || passengers is null || passengers.Count != pax || passengers.Any(p =>
            string.IsNullOrWhiteSpace(p.Name) ||
            string.IsNullOrWhiteSpace(p.Gender) ||
            string.IsNullOrWhiteSpace(p.PassportNumber) ||
            !System.Text.RegularExpressions.Regex.IsMatch(p.PassportNumber.Trim(), @"^[A-Za-z]\d{8}$") ||
            !p.PassportExpiryDate.HasValue ||
            p.PassportExpiryDate.Value.Date <= DateTime.Today))
        {
            error = "Enter a name, gender, valid passport number (1 letter followed by 8 digits), and a future passport expiry date for every passenger.";
            return false;
        }
        return true;
    }

    private bool TryCreatePassengers(Flight flight, int pax, List<PassengerBookingInputVM>? inputs, out List<CheckoutPassengerVM>? passengers, out string? error)
    {
        passengers = null;
        if (!ValidatePassengerDetails(pax, inputs, out error))
            return false;
        if (inputs.Select(p => p.SeatId).Distinct().Count() != pax)
        {
            error = "Each passenger must have a different seat.";
            return false;
        }
        var requestedSeatIds = inputs.Select(p => p.SeatId).ToList();
        var seats = db.Seats.Where(s => s.FlightId == flight.FlightId && requestedSeatIds.Contains(s.SeatId)).ToDictionary(s => s.SeatId);
        var occupiedSeatIds = GetOccupiedSeatIds(flight.FlightId, requestedSeatIds);
        if (seats.Count != pax || seats.Keys.Any(occupiedSeatIds.Contains))
        {
            error = "One or more selected seats are no longer available.";
            return false;
        }
        var mealIds = inputs.Where(p => p.MealId.GetValueOrDefault() > 0).Select(p => p.MealId!.Value).Distinct().ToList();
        var meals = db.Meals.Where(m => mealIds.Contains(m.MealId)).ToDictionary(m => m.MealId);
        if (meals.Count != mealIds.Count)
        {
            error = "One or more selected meals are unavailable.";
            return false;
        }
        passengers = inputs.Select((p, index) =>
        {
            meals.TryGetValue(p.MealId ?? 0, out var meal);
            return new CheckoutPassengerVM
            {
                PassengerIndex = index + 1, Name = p.Name.Trim(), Gender = p.Gender, PassportNumber = p.PassportNumber.Trim(), PassportExpiryDate = p.PassportExpiryDate!.Value,
                SeatId = p.SeatId, SeatNumber = seats[p.SeatId].SeatNumber, MealId = meal?.MealId, MealName = meal?.MealName ?? "No In-Flight Meal", MealPrice = meal?.Price ?? 0, FlightFare = flight.BasePrice
            };
        }).ToList();
        return true;
    }

    private List<CheckoutPassengerVM> GeneratePassengers(Member? member, List<Seat> seats, Meal? selectedMeal, decimal basePrice)
    {
        var sampleNames = new[]
        {
            (Name: "Alexander Lee", Gender: "Male", Passport: "A8273619"),
            (Name: "Sophia Chen", Gender: "Female", Passport: "B9182734"),
            (Name: "Marcus Tan", Gender: "Male", Passport: "C5647382"),
            (Name: "Emily Wong", Gender: "Female", Passport: "D7462819"),
            (Name: "Lucas Lim", Gender: "Male", Passport: "E3829104"),
            (Name: "Chloe Ng", Gender: "Female", Passport: "F9283741"),
            (Name: "Benjamin Low", Gender: "Male", Passport: "G6192834"),
            (Name: "Olivia Yap", Gender: "Female", Passport: "H8273641")
        };

        var passengers = new List<CheckoutPassengerVM>();

        for (int i = 0; i < seats.Count; i++)
        {
            string name, gender, passport;

            if (i == 0 && member != null)
            {
                name = string.IsNullOrWhiteSpace(member.Name) ? "Primary Passenger" : member.Name;
                gender = "Male";
                passport = string.IsNullOrWhiteSpace(member.PassportNo) ? "A1029384" : member.PassportNo;
            }
            else
            {
                var sample = sampleNames[(i - 1) % sampleNames.Length];
                name = sample.Name;
                gender = sample.Gender;
                passport = sample.Passport;
            }

            passengers.Add(new CheckoutPassengerVM
            {
                PassengerIndex = i + 1,
                Name = name,
                Gender = gender,
                PassportNumber = passport,
                SeatId = seats[i].SeatId,
                SeatNumber = seats[i].SeatNumber,
                MealId = selectedMeal?.MealId,
                MealName = selectedMeal != null ? selectedMeal.MealName : "No In-Flight Meal",
                MealPrice = selectedMeal?.Price ?? 0,
                FlightFare = basePrice
            });
        }

        return passengers;
    }

    private void PopulateFlightLists()
    {
        ViewBag.Airports = db.Airports
            .OrderBy(a => a.AirportName)
            .Select(a => new SelectListItem(a.AirportName, a.AirportId.ToString()))
            .ToList();

        ViewBag.FlightCompanies = db.FlightCompanies
            .OrderBy(c => c.CompanyName)
            .Select(c => new SelectListItem(c.CompanyName, c.FlightCompanyId.ToString()))
            .ToList();
    }

    private void PopulateAirportCountries()
    {
        ViewBag.Countries = db.Countries
            .OrderBy(c => c.CountryName)
            .Select(c => new SelectListItem(c.CountryName, c.CountryId.ToString()))
            .ToList();
    }

    private void EnsureFlightSeats(int flightId)
    {
        if (db.Seats.Any(s => s.FlightId == flightId)) return;

        var seatNumbers = new[]
        {
            "A1", "A2", "B1", "B2", "C1", "C2",
            "D1", "D2", "E1", "E2", "F1", "F2"
        };

        db.Seats.AddRange(seatNumbers.Select(number => new Seat
        {
            FlightId = flightId,
            SeatNumber = number,
            SeatAvailability = true
        }));
        db.SaveChanges();
    }

    private HashSet<int> GetOccupiedSeatIds(int flightId, List<int>? seatIds = null)
    {
        var bookings = db.BookingPassengers
            .Where(bp => bp.Booking.FlightId == flightId && bp.Booking.BookingStatus != "Cancelled");

        if (seatIds is { Count: > 0 })
            bookings = bookings.Where(bp => seatIds.Contains(bp.SeatId));

        return bookings.Select(bp => bp.SeatId).Distinct().ToHashSet();
    }

    private sealed record BatchFlightOperation(string Action, int FlightId, Flight? Flight);

    private FlightSearchVM CreateFlightSearchVM()
    {
        var vm = new FlightSearchVM();
        PopulateFlightSearchLists(vm);
        return vm;
    }

    private void PopulateFlightSearchLists(FlightSearchVM vm)
    {
        vm.Countries = db.Countries.OrderBy(c => c.CountryName)
            .Select(c => new CountryOptionVM(c.CountryId, c.CountryName, c.CountryCode)).ToList();
        vm.Airports = db.Airports.OrderBy(a => a.AirportName)
            .Select(a => new AirportOptionVM(a.AirportId, a.AirportName, a.CountryId)).ToList();
    }

    private void ValidateFlightSearch(FlightSearchVM vm)
    {
        if (vm.TravelDate.HasValue && vm.TravelDate.Value < DateOnly.FromDateTime(DateTime.Today))
            ModelState.AddModelError(nameof(vm.TravelDate), "Travel date cannot be earlier than today.");
        if (vm.DepartureAirportId > 0 && !db.Airports.Any(a => a.AirportId == vm.DepartureAirportId && a.CountryId == vm.DepartureCountryId))
            ModelState.AddModelError(nameof(vm.DepartureAirportId), "Select an airport in the departure country.");
        if (vm.DestinationAirportId > 0 && !db.Airports.Any(a => a.AirportId == vm.DestinationAirportId && a.CountryId == vm.DestinationCountryId))
            ModelState.AddModelError(nameof(vm.DestinationAirportId), "Select an airport in the destination country.");
        if (vm.DepartureAirportId > 0 && vm.DepartureAirportId == vm.DestinationAirportId)
            ModelState.AddModelError(nameof(vm.DestinationAirportId), "Destination airport must be different from the departure airport.");
    }


}
