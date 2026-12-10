using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using X.PagedList.Extensions;

namespace AirlineSystem.Controllers;

[Authorize]
public class AdminController(DB db, Helper hp) : Controller
{
    private const int FlightsPerPage = 10;
    private const int BookingsPerPage = 10;
    private const string MasterAdminEmail = "a1@gmail.com";

    private bool IsMasterAdmin() =>
        string.Equals(User.Identity?.Name, MasterAdminEmail, StringComparison.OrdinalIgnoreCase);

    // GET: Admin/
    [Authorize(Roles = "Admin")]
    public IActionResult Index()
    {
        var model = db.Users;
        return View(model);
    }

    [Authorize(Roles = "Admin")]
    public IActionResult AirlinesList()
    {
        var airlines = db.FlightCompanies
            .AsNoTracking()
            .OrderBy(company => company.CompanyName)
            .ToList();

        return View("~/Views/Admin/Airlines.cshtml", airlines);
    }

    // GET: Admin/Queries
    [Route("Admin/Queries")]
    [Authorize(Roles = "Admin")]
    public IActionResult Queries(int? memberId)
    {
        var allMembers = db.Members.ToList();
        var threads = new List<AdminChatThreadVM>();

        foreach (var m in allMembers)
        {
            var lastMsg = db.ChatMessages
                .Where(c => c.MemberId == m.Id)
                .OrderByDescending(c => c.SentAt)
                .ThenByDescending(c => c.Id)
                .FirstOrDefault();

            if (lastMsg != null)
            {
                threads.Add(new AdminChatThreadVM
                {
                    MemberId = m.Id,
                    MemberName = m.Name,
                    MemberEmail = m.Email,
                    PhotoURL = m.PhotoURL,
                    LastMessage = lastMsg.Message,
                    LastSentAt = lastMsg.SentAt,
                    LastFromAdmin = lastMsg.IsFromAdmin
                });
            }
        }

        // Sort threads by most recent message
        threads = threads.OrderByDescending(t => t.LastSentAt).ToList();

        int? selectedId = memberId;
        if (!selectedId.HasValue && threads.Count > 0)
        {
            selectedId = threads[0].MemberId;
        }

        var vm = new AdminQueriesVM
        {
            Threads = threads,
            SelectedMemberId = selectedId
        };

        if (selectedId.HasValue)
        {
            vm.SelectedMember = db.Members.Find(selectedId.Value);
            vm.Messages = db.ChatMessages
                .Where(c => c.MemberId == selectedId.Value)
                .OrderBy(c => c.SentAt)
                .ThenBy(c => c.Id)
                .ToList();
        }

        return View(vm);
    }

    // GET: Admin/GetMessages?memberId=1
    [HttpGet]
    [Authorize(Roles = "Admin")]
    public IActionResult GetMessages(int memberId)
    {
        var member = db.Members.Find(memberId);
        var messages = db.ChatMessages
            .Where(m => m.MemberId == memberId)
            .OrderBy(m => m.SentAt)
            .ThenBy(m => m.Id)
            .Select(m => new
            {
                id = m.Id,
                memberId = m.MemberId,
                senderId = m.SenderId,
                senderName = m.SenderName,
                isFromAdmin = m.IsFromAdmin,
                message = m.Message,
                sentAt = m.SentAt.ToString("g")
            })
            .ToList();

        return Json(new
        {
            memberName = member?.Name ?? "Member",
            memberEmail = member?.Email ?? "",
            photoURL = member?.PhotoURL ?? "",
            messages
        });
    }

    // GET: Admin/UserManagement
    [Authorize(Roles = "Admin")]
    public IActionResult UserManagement(string? name, string? role, string? sort, string? dir, int page = 1)
    {
        // (1) Searching (by Name or Email)
        ViewBag.Name = name = name?.Trim() ?? "";
        var searched = db.Users.Where(u => u.Name.Contains(name) || u.Email.Contains(name));

        // (2) Filtering (by Role: All, Admin, Member)
        ViewBag.Role = role;
        var filtered = searched.Where(u => role == null ||
                                            (role == "Admin" && u is Admin) ||
                                            (role == "Member" && u is Member));

        // (3) Sorting
        ViewBag.Sort = sort;
        ViewBag.Dir = dir;

        Func<User, object> fn = sort switch
        {
            "Email" => u => u.Email,
            "Name" => u => u.Name,
            "Role" => u => u.Role,
            "Status" => u => u.Status ?? "",
            _ => u => u.Id,
        };

        var sorted = dir == "des" ?
                        filtered.OrderByDescending(fn) :
                        filtered.OrderBy(fn);

        // (4) Paging (5 users per page)
        if (page < 1)
        {
            return RedirectToAction(null, new { name, role, sort, dir, page = 1 });
        }

        var m = sorted.ToPagedList(page, 5);

        if (page > m.PageCount && m.PageCount > 0)
        {
            return RedirectToAction(null, new { name, role, sort, dir, page = m.PageCount });
        }
    
        // (5) AJAX check
        if (Request.IsAjax())
        {
            return PartialView("_UserTable", m);
        }

        return View(m);
    }

    // GET: Admin/CreateAdmin
    [Authorize(Roles = "Admin")]
    public IActionResult CreateAdmin()
    {
        if (!IsMasterAdmin()) return Forbid();
        return View();
    }

    // POST: Admin/CreateAdmin
    [Authorize(Roles = "Admin")]
    [HttpPost]
    public IActionResult CreateAdmin(CreateAdminVM vm)
    {
        if (!IsMasterAdmin()) return Forbid();

        var email = vm.Email?.Trim() ?? "";
        if (db.Users.Any(u => u.Email == email))
        {
            ModelState.AddModelError("Email", "Email is already registered.");
        }

        if (ModelState.IsValid)
        {
            db.Admins.Add(new Admin
            {
                Email = email,
                Name = vm.Name.Trim(),
                Hash = hp.HashPassword(vm.Password)
            });
            db.SaveChanges();

            TempData["Info"] = $"Admin {vm.Name.Trim()} created.";
            return RedirectToAction(nameof(UserManagement));
        }

        return View(vm);
    }

    // GET: Admin/EditAdmin?id=1
    [Authorize(Roles = "Admin")]
    public IActionResult EditAdmin(int id)
    {
        if (!IsMasterAdmin()) return Forbid();

        var admin = db.Admins.Find(id);
        if (admin == null)
        {
            return RedirectToAction(nameof(UserManagement));
        }

        return View(new EditAdminVM
        {
            Id = admin.Id,
            Email = admin.Email,
            Name = admin.Name
        });
    }

    // POST: Admin/EditAdmin
    [Authorize(Roles = "Admin")]
    [HttpPost]
    public IActionResult EditAdmin(EditAdminVM vm)
    {
        if (!IsMasterAdmin()) return Forbid();

        var admin = db.Admins.Find(vm.Id);
        if (admin == null)
        {
            return RedirectToAction(nameof(UserManagement));
        }

        var isTargetMaster = string.Equals(admin.Email, MasterAdminEmail, StringComparison.OrdinalIgnoreCase);
        var email = isTargetMaster ? admin.Email : (vm.Email?.Trim() ?? "");

        if (!isTargetMaster && db.Users.Any(u => u.Email == email && u.Id != admin.Id))
        {
            ModelState.AddModelError("Email", "Email is already used by another account.");
        }

        if (ModelState.IsValid)
        {
            admin.Email = email;
            admin.Name = vm.Name.Trim();

            if (!string.IsNullOrWhiteSpace(vm.NewPassword))
            {
                admin.Hash = hp.HashPassword(vm.NewPassword);
            }

            db.SaveChanges();
            TempData["Info"] = $"Admin {admin.Name} updated.";
            return RedirectToAction(nameof(UserManagement));
        }

        vm.Email = admin.Email;
        return View(vm);
    }

    // POST: Admin/DeleteAdmin?id=1
    [Authorize(Roles = "Admin")]
    [HttpPost]
    public IActionResult DeleteAdmin(int id)
    {
        if (!IsMasterAdmin()) return Forbid();

        var admin = db.Admins.Find(id);
        if (admin == null)
        {
            return RedirectToAction(nameof(UserManagement));
        }

        if (string.Equals(admin.Email, MasterAdminEmail, StringComparison.OrdinalIgnoreCase))
        {
            TempData["Info"] = "Master admin account cannot be deleted.";
            return RedirectToAction(nameof(UserManagement));
        }

        db.Admins.Remove(admin);
        db.SaveChanges();

        TempData["Info"] = $"Admin {admin.Name} deleted.";
        return RedirectToAction(nameof(UserManagement));
    }

    // GET: Admin/AdminFlightTable?page=1&searchBy=DepartureCountry&searchTerm=Malaysia
    [Authorize(Roles = "Admin")]
    public IActionResult AdminFlightTable(int page = 1, string searchBy = "DepartureCountry", string searchTerm = "", string sortBy = "", string sortDirection = "", bool partial = false)
    {
        searchTerm = searchTerm.Trim();
        var totalAvailableFlights = db.Flights.Count();
        var flightsQuery = db.Flights
            .Include(f => f.FlightCompany)
            .Include(f => f.DepartureAirport).ThenInclude(a => a.Country)
            .Include(f => f.ArrivalAirport).ThenInclude(a => a.Country)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            switch (searchBy)
            {
                case "DepartureCountry":
                    flightsQuery = flightsQuery.Where(f => f.DepartureAirport.Country!.CountryName.Contains(searchTerm));
                    break;
                case "DestinationCountry":
                    flightsQuery = flightsQuery.Where(f => f.ArrivalAirport.Country!.CountryName.Contains(searchTerm));
                    break;
                case "DepartureAirport":
                    flightsQuery = flightsQuery.Where(f => f.DepartureAirport.AirportName.Contains(searchTerm));
                    break;
                case "DestinationAirport":
                    flightsQuery = flightsQuery.Where(f => f.ArrivalAirport.AirportName.Contains(searchTerm));
                    break;
                case "TravelDate":
                    if (DateOnly.TryParse(searchTerm, out var travelDate))
                    {
                        var startOfDay = travelDate.ToDateTime(TimeOnly.MinValue);
                        var nextDay = startOfDay.AddDays(1);
                        flightsQuery = flightsQuery.Where(f => f.DepartureTime >= startOfDay && f.DepartureTime < nextDay);
                    }
                    else
                    {
                        flightsQuery = flightsQuery.Where(_ => false);
                    }
                    break;
                default:
                    searchBy = "DepartureCountry";
                    flightsQuery = flightsQuery.Where(f => f.DepartureAirport.Country!.CountryName.Contains(searchTerm));
                    break;
            }
        }
        else if (searchBy is not ("DepartureCountry" or "DestinationCountry" or "DepartureAirport" or "DestinationAirport" or "TravelDate"))
        {
            searchBy = "DepartureCountry";
        }

        if (sortBy is not ("FlightNumber" or "TravelDate"))
        {
            sortBy = "FlightNumber";
            sortDirection = "desc";
        }
        else if (sortDirection is not ("asc" or "desc"))
        {
            sortDirection = sortBy == "FlightNumber" ? "desc" : "asc";
        }

        var totalFlights = flightsQuery.Count();
        var pageCount = (int)Math.Ceiling(totalFlights / (double)FlightsPerPage);
        page = Math.Max(page, 1);

        if (pageCount > 0 && page > pageCount)
            return RedirectToAction(nameof(AdminFlightTable), new { page = pageCount, searchBy, searchTerm, sortBy, sortDirection });

        // Flight numbers are generated from FlightId, so FlightId preserves their numeric order.
        var orderedFlights = sortBy == "TravelDate" && sortDirection == "desc"
            ? flightsQuery.OrderByDescending(f => f.DepartureTime)
            : sortBy == "TravelDate"
                ? flightsQuery.OrderBy(f => f.DepartureTime)
                : sortDirection == "asc"
                    ? flightsQuery.OrderBy(f => f.FlightId)
                    : flightsQuery.OrderByDescending(f => f.FlightId);

        var flights = orderedFlights
            .ThenBy(f => f.FlightId)
            .Skip((page - 1) * FlightsPerPage)
            .Take(FlightsPerPage)
            .ToList();

        var viewModel = new AdminFlightTableVM
        {
            Flights = flights,
            Page = page,
            PageCount = pageCount,
            TotalFlights = totalFlights,
            TotalAvailableFlights = totalAvailableFlights,
            SearchBy = searchBy,
            SearchTerm = searchTerm,
            SortBy = sortBy,
            SortDirection = sortDirection
        };

        return partial
            ? PartialView("AdminFlightTableResults", viewModel)
            : View(viewModel);
    }

    // GET: Admin/Summary
    [Authorize(Roles = "Admin")]
    public IActionResult Summary()
    {
        var bookings = db.Bookings
            .AsNoTracking()
            .Include(b => b.Flight).ThenInclude(f => f.DepartureAirport)
            .Include(b => b.Flight).ThenInclude(f => f.ArrivalAirport)
            .ToList();

        var bookingsByMonth = bookings
            .GroupBy(b => new { b.BookingDate.Year, b.BookingDate.Month })
            .OrderBy(g => g.Key.Year)
            .ThenBy(g => g.Key.Month)
            .ToList();

        var popularRoutes = bookings
            .GroupBy(b => $"{b.Flight.DepartureAirport.AirportName} → {b.Flight.ArrivalAirport.AirportName}")
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .Take(5)
            .ToList();

        return View(new AdminSummaryVM
        {
            TotalBookings = bookings.Count,
            BookingMonthLabels = bookingsByMonth
                .Select(g => new DateTime(g.Key.Year, g.Key.Month, 1).ToString("MMM yyyy"))
                .ToList(),
            BookingMonthCounts = bookingsByMonth.Select(g => g.Count()).ToList(),
            PopularRouteLabels = popularRoutes.Select(g => g.Key).ToList(),
            PopularRouteCounts = popularRoutes.Select(g => g.Count()).ToList()
        });
    }

    [HttpGet]
    [Authorize(Roles = "Admin")]
    public IActionResult Bookings(string? searchReference, string? statusFilter, string? sortBy, string? sortDirection, int page = 1)
    {
        var vm = hp.BuildBookingListVM(
            db.Bookings,
            searchReference,
            statusFilter,
            sortBy,
            sortDirection,
            page,
            isAdmin: true,
            pageSize: BookingsPerPage);

        return Request.IsAjax()
            ? PartialView("_BookingListResults", vm)
            : View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> CancelBookings(
        int[]? bookingIds,
        string? searchReference,
        string? statusFilter,
        string? sortBy,
        string? sortDirection,
        int page = 1)
    {
        var selectedIds = (bookingIds ?? []).Where(id => id > 0).Distinct().ToList();
        if (selectedIds.Count == 0)
        {
            TempData["Info"] = "Select at least one confirmed booking to cancel.";
            return RedirectToAction(nameof(Bookings), new { searchReference, statusFilter, sortBy, sortDirection, page });
        }

        var bookings = db.Bookings
            .Include(b => b.BookingPassengers)
            .Include(b => b.Member)
            .Where(b => selectedIds.Contains(b.BookingId) && b.BookingStatus != "Cancelled")
            .ToList();

        if (bookings.Count == 0)
        {
            TempData["Info"] = "No active bookings were selected for cancellation.";
            return RedirectToAction(nameof(Bookings), new { searchReference, statusFilter, sortBy, sortDirection, page });
        }

        var bookingIdsToCancel = bookings.Select(b => b.BookingId).ToHashSet();
        var seatIds = bookings.SelectMany(b => b.BookingPassengers).Select(bp => bp.SeatId).Distinct().ToList();
        using var transaction = db.Database.BeginTransaction();
        foreach (var booking in bookings)
            booking.BookingStatus = "Cancelled";

        var seatsStillInUse = db.BookingPassengers
            .Where(bp => seatIds.Contains(bp.SeatId)
                && !bookingIdsToCancel.Contains(bp.BookingId)
                && bp.Booking.BookingStatus != "Cancelled")
            .Select(bp => bp.SeatId)
            .Distinct()
            .ToHashSet();

        var seats = db.Seats.Where(s => seatIds.Contains(s.SeatId)).ToList();
        foreach (var seat in seats)
            seat.SeatAvailability = !seatsStillInUse.Contains(seat.SeatId);

        db.SaveChanges();
        transaction.Commit();

        var memberPhoneNumbers = bookings
            .Select(b => b.Member?.PhoneNumber)
            .Where(phone => !string.IsNullOrWhiteSpace(phone))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var phoneNumber in memberPhoneNumbers)
            await hp.SendBookingSmsAsync(phoneNumber, "sms_feedback_surveys");

        TempData["Info"] = $"{bookings.Count} booking(s) cancelled successfully.";
        return RedirectToAction(nameof(Bookings), new { searchReference, statusFilter, sortBy, sortDirection, page });
    }

    [HttpGet]
    [Authorize(Roles = "Admin")]
    public IActionResult BookingDetails(int bookingId)
    {
        var booking = db.Bookings
            .Include(b => b.Member)
            .Include(b => b.Flight).ThenInclude(f => f.FlightCompany)
            .Include(b => b.Flight).ThenInclude(f => f.DepartureAirport)
            .Include(b => b.Flight).ThenInclude(f => f.ArrivalAirport)
            .Include(b => b.BookingPassengers).ThenInclude(bp => bp.Seat)
            .Include(b => b.BookingPassengers).ThenInclude(bp => bp.Passenger).ThenInclude(p => p.Nationality)
            .Include(b => b.BookingPassengers).ThenInclude(bp => bp.Meal)
            .Include(b => b.Payment)
            .FirstOrDefault(b => b.BookingId == bookingId);

        if (booking is null)
            return NotFound();

        return View("~/Views/Home/BookingDetails.cshtml", booking);
    }

    // GET: Admin/AdminFlightDetail?flightId=1
    [Authorize(Roles = "Admin")]
    public IActionResult AdminFlightDetail(int flightId)
    {
        var flight = db.Flights
            .Include(f => f.FlightCompany)
            .Include(f => f.DepartureAirport).ThenInclude(a => a.Country)
            .Include(f => f.ArrivalAirport).ThenInclude(a => a.Country)
            .FirstOrDefault(f => f.FlightId == flightId);

        return flight is null ? NotFound() : View(CreateAdminFlightDetailVM(flight));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public IActionResult AdminFlightDetail(AdminFlightDetailVM vm)
    {
        ValidateAdminFlight(vm);
        var flight = db.Flights.FirstOrDefault(f => f.FlightId == vm.FlightId);
        if (flight is null)
            return NotFound();

        if (!ModelState.IsValid)
        {
            PopulateAdminFlightLists(vm);
            return View(vm);
        }

        flight.DepartureAirportId = vm.DepartureAirportId;
        flight.ArrivalAirportId = vm.ArrivalAirportId;
        flight.FlightCompanyId = vm.FlightCompanyId;
        flight.DepartureTime = vm.DepartureDateTime!.Value;
        flight.ArrivalTime = vm.ArrivalDateTime!.Value;
        flight.BasePrice = vm.BasePrice;
        db.SaveChanges();

        TempData["Info"] = "Flight details updated successfully.";
        return RedirectToAction(nameof(AdminFlightDetail), new { flightId = flight.FlightId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public IActionResult DeleteFlight(int flightId)
    {
        return DeleteFlights([flightId]);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public IActionResult DeleteFlights(int[]? flightIds)
    {
        var selectedFlightIds = (flightIds ?? [])
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        if (selectedFlightIds.Count == 0)
        {
            TempData["Info"] = "Select at least one flight to delete.";
            return RedirectToAction(nameof(AdminFlightTable));
        }

        var flights = db.Flights.Where(f => selectedFlightIds.Contains(f.FlightId)).ToList();
        if (flights.Count == 0)
            return NotFound();

        using var transaction = db.Database.BeginTransaction();
        var bookingIds = db.Bookings.Where(b => selectedFlightIds.Contains(b.FlightId)).Select(b => b.BookingId).ToList();
        var seatIds = db.Seats.Where(s => selectedFlightIds.Contains(s.FlightId)).Select(s => s.SeatId).ToList();

        db.BookingPassengers.RemoveRange(db.BookingPassengers.Where(bp => bookingIds.Contains(bp.BookingId) || seatIds.Contains(bp.SeatId)));
        db.Payments.RemoveRange(db.Payments.Where(p => bookingIds.Contains(p.BookingId)));
        db.Bookings.RemoveRange(db.Bookings.Where(b => selectedFlightIds.Contains(b.FlightId)));
        db.Seats.RemoveRange(db.Seats.Where(s => selectedFlightIds.Contains(s.FlightId)));
        db.Flights.RemoveRange(flights);
        db.SaveChanges();
        transaction.Commit();

        TempData["Info"] = $"{flights.Count} flight record(s) deleted successfully.";
        return RedirectToAction(nameof(AdminFlightTable));
    }

    [Authorize(Roles = "Admin")]
    public IActionResult CreateFlight()
    {
        PopulateFlightLists();
        var today = DateTime.Today;
        return View("~/Views/Home/CreateFlight.cshtml", new CreateFlightVM { DepartureTime = today, ArrivalTime = today.AddHours(2) });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public IActionResult CreateFlight(CreateFlightVM vm)
    {
        ValidateCreateFlight(vm);
        if (!ModelState.IsValid)
        {
            PopulateFlightLists();
            return View("~/Views/Home/CreateFlight.cshtml", vm);
        }

        var flight = new Flight
        {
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
        EnsureFlightSeats(flight.FlightId);
        db.SaveChanges();

        TempData["Info"] = "Flight created successfully.";
        return RedirectToAction(nameof(AdminFlightTable));
    }

    [Authorize(Roles = "Admin")]
    public IActionResult AirportsList()
    {
        var airports = db.Airports.AsNoTracking().Include(a => a.Country)
            .OrderBy(a => a.Country!.CountryName).ThenBy(a => a.AirportName).ToList();
        return View("~/Views/Admin/Airports.cshtml", airports);
    }

    [Authorize(Roles = "Admin")]
    public IActionResult AddAirport()
    {
        PopulateAirportCountries();
        return View("~/Views/Admin/AddAirport.cshtml", new Airport());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public IActionResult AddAirport(Airport airport)
    {
        var airportName = airport.AirportName?.Trim();
        if (string.IsNullOrWhiteSpace(airportName))
            ModelState.AddModelError(nameof(airport.AirportName), "Airport name is required.");
        if (!db.Countries.Any(c => c.CountryId == airport.CountryId))
            ModelState.AddModelError(nameof(airport.CountryId), "Please select a valid country.");

        if (!ModelState.IsValid)
        {
            PopulateAirportCountries();
            return View("~/Views/Admin/AddAirport.cshtml", airport);
        }

        db.Airports.Add(new Airport { AirportName = airportName!, CountryId = airport.CountryId });
        db.SaveChanges();
        TempData["Info"] = "New airport added successfully.";
        return RedirectToAction(nameof(AirportsList));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public IActionResult DeleteAirport(int airportId)
    {
        var airport = db.Airports.Find(airportId);
        if (airport is null)
        {
            TempData["Info"] = "That airport no longer exists.";
            return RedirectToAction(nameof(AirportsList));
        }

        if (db.Flights.Any(f => f.DepartureAirportId == airportId || f.ArrivalAirportId == airportId))
        {
            TempData["Info"] = $"{airport.AirportName} cannot be deleted because it is used by an existing flight.";
            return RedirectToAction(nameof(AirportsList));
        }

        db.Airports.Remove(airport);
        db.SaveChanges();
        TempData["Info"] = $"{airport.AirportName} has been deleted.";
        return RedirectToAction(nameof(AirportsList));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public IActionResult BulkFlights(CreateFlightVM vm)
    {
        var rows = (vm.BatchRows ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(row => !string.IsNullOrWhiteSpace(row)).ToList();
        var errors = new List<string>();
        var operations = new List<BatchFlightOperation>();
        if (rows.Count == 0) errors.Add("Enter at least one batch row.");

        var airportIds = db.Airports.Select(a => a.AirportId).ToHashSet();
        var companyIds = db.FlightCompanies.Select(c => c.FlightCompanyId).ToHashSet();
        var flights = db.Flights.ToDictionary(f => f.FlightId);
        for (var index = 0; index < rows.Count; index++)
        {
            var rowNumber = index + 1;
            var columns = rows[index].Split(',', StringSplitOptions.TrimEntries);
            if (index == 0 && columns[0].Equals("Action", StringComparison.OrdinalIgnoreCase)) continue;
            if (columns.Length != 8) { errors.Add($"Row {rowNumber}: expected 8 comma-separated columns."); continue; }
            var action = columns[0].ToUpperInvariant();
            if (action is not ("INSERT" or "UPDATE" or "DELETE")) { errors.Add($"Row {rowNumber}: action must be INSERT, UPDATE, or DELETE."); continue; }
            var hasFlightId = int.TryParse(columns[1], out var flightId) && flightId > 0;
            if (action == "DELETE")
            {
                if (!hasFlightId) errors.Add($"Row {rowNumber}: a valid FlightId is required for DELETE.");
                else if (!flights.ContainsKey(flightId)) errors.Add($"Row {rowNumber}: flight ID {flightId} does not exist.");
                else operations.Add(new BatchFlightOperation(action, flightId, null));
                continue;
            }
            if (action == "UPDATE" && (!hasFlightId || !flights.ContainsKey(flightId))) { errors.Add($"Row {rowNumber}: a valid existing FlightId is required for UPDATE."); continue; }
            if (!int.TryParse(columns[2], out var companyId) || !companyIds.Contains(companyId) ||
                !int.TryParse(columns[3], out var departureAirportId) || !airportIds.Contains(departureAirportId) ||
                !int.TryParse(columns[4], out var arrivalAirportId) || !airportIds.Contains(arrivalAirportId) ||
                !DateTime.TryParse(columns[5], CultureInfo.InvariantCulture, DateTimeStyles.None, out var departureTime) ||
                !DateTime.TryParse(columns[6], CultureInfo.InvariantCulture, DateTimeStyles.None, out var arrivalTime) ||
                !decimal.TryParse(columns[7], CultureInfo.InvariantCulture, out var basePrice) ||
                basePrice <= 0 || departureAirportId == arrivalAirportId || arrivalTime <= departureTime)
            { errors.Add($"Row {rowNumber}: check the flight details, IDs, times, and price."); continue; }
            operations.Add(new BatchFlightOperation(action, flightId, new Flight { FlightNumber = $"PENDING-{Guid.NewGuid():N}", FlightCompanyId = companyId, DepartureAirportId = departureAirportId, ArrivalAirportId = arrivalAirportId, DepartureTime = departureTime, ArrivalTime = arrivalTime, BasePrice = basePrice }));
        }

        if (errors.Count > 0)
        {
            ViewBag.BulkErrors = errors;
            PopulateFlightLists();
            return View("~/Views/Home/CreateFlight.cshtml", vm);
        }

        using var transaction = db.Database.BeginTransaction();
        foreach (var operation in operations)
        {
            if (operation.Action == "INSERT") { db.Flights.Add(operation.Flight!); continue; }
            if (operation.Action == "UPDATE")
            {
                var flight = flights[operation.FlightId]; var replacement = operation.Flight!;
                flight.FlightCompanyId = replacement.FlightCompanyId; flight.DepartureAirportId = replacement.DepartureAirportId;
                flight.ArrivalAirportId = replacement.ArrivalAirportId; flight.DepartureTime = replacement.DepartureTime;
                flight.ArrivalTime = replacement.ArrivalTime; flight.BasePrice = replacement.BasePrice;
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
        { var flight = operation.Flight!; flight.FlightNumber = $"DJ{flight.FlightId:D3}"; EnsureFlightSeats(flight.FlightId); }
        db.SaveChanges();
        transaction.Commit();
        TempData["Info"] = $"Applied {operations.Count} batch flight operation(s).";
        return RedirectToAction(nameof(CreateFlight));
    }

    private AdminFlightDetailVM CreateAdminFlightDetailVM(Flight flight)
    {
        var vm = new AdminFlightDetailVM
        {
            FlightId = flight.FlightId,
            FlightNumber = flight.FlightNumber,
            FlightCompanyId = flight.FlightCompanyId,
            DepartureCountryId = flight.DepartureAirport.CountryId,
            DepartureAirportId = flight.DepartureAirportId,
            DestinationCountryId = flight.ArrivalAirport.CountryId,
            ArrivalAirportId = flight.ArrivalAirportId,
            DepartureDateTime = flight.DepartureTime,
            ArrivalDateTime = flight.ArrivalTime,
            BasePrice = flight.BasePrice
        };
        PopulateAdminFlightLists(vm);
        return vm;
    }

    private void PopulateAdminFlightLists(AdminFlightDetailVM vm)
    {
        vm.Countries = db.Countries.OrderBy(c => c.CountryName)
            .Select(c => new CountryOptionVM(c.CountryId, c.CountryName, c.CountryCode)).ToList();
        vm.Airports = db.Airports.OrderBy(a => a.AirportName)
            .Select(a => new AirportOptionVM(a.AirportId, a.AirportName, a.CountryId)).ToList();
        vm.FlightCompanies = db.FlightCompanies.OrderBy(company => company.CompanyName).ToList();
    }

    private void ValidateAdminFlight(AdminFlightDetailVM vm)
    {
        if (vm.DepartureDateTime.HasValue && vm.DepartureDateTime.Value.Date < DateTime.Today)
            ModelState.AddModelError(nameof(vm.DepartureDateTime), "Travel date and time cannot be earlier than today.");
        if (vm.DepartureDateTime.HasValue && vm.ArrivalDateTime.HasValue && vm.ArrivalDateTime <= vm.DepartureDateTime)
            ModelState.AddModelError(nameof(vm.ArrivalDateTime), "Arrival date and time must be after the travel date and time.");
        if (vm.DepartureCountryId > 0 && vm.DepartureCountryId == vm.DestinationCountryId)
            ModelState.AddModelError(nameof(vm.DestinationCountryId), "Departure country and Destination country cannot be the same.");
        if (!db.FlightCompanies.Any(company => company.FlightCompanyId == vm.FlightCompanyId))
            ModelState.AddModelError(nameof(vm.FlightCompanyId), "Select a valid flight company.");
        if (!db.Airports.Any(a => a.AirportId == vm.DepartureAirportId && a.CountryId == vm.DepartureCountryId))
            ModelState.AddModelError(nameof(vm.DepartureAirportId), "Select an airport in the departure country.");
        if (!db.Airports.Any(a => a.AirportId == vm.ArrivalAirportId && a.CountryId == vm.DestinationCountryId))
            ModelState.AddModelError(nameof(vm.ArrivalAirportId), "Select an airport in the destination country.");
        if (vm.DepartureAirportId > 0 && vm.DepartureAirportId == vm.ArrivalAirportId)
            ModelState.AddModelError(nameof(vm.ArrivalAirportId), "Destination airport must be different from the departure airport.");
    }

    private void ValidateCreateFlight(CreateFlightVM vm)
    {
        if (vm.DepartureTime.Date < DateTime.Today) ModelState.AddModelError(nameof(vm.DepartureTime), "Departure time cannot be before today.");
        if (vm.ArrivalTime.Date < DateTime.Today) ModelState.AddModelError(nameof(vm.ArrivalTime), "Arrival time cannot be before today.");
        if (vm.DepartureAirportId == vm.ArrivalAirportId) ModelState.AddModelError(nameof(vm.ArrivalAirportId), "Destination airport must be different from the departure airport.");
        if (vm.ArrivalTime <= vm.DepartureTime) ModelState.AddModelError(nameof(vm.ArrivalTime), "Arrival time must be after departure time.");
        if (vm.DepartureAirportId > 0 && !db.Airports.Any(a => a.AirportId == vm.DepartureAirportId)) ModelState.AddModelError(nameof(vm.DepartureAirportId), "The selected departure airport does not exist.");
        if (vm.ArrivalAirportId > 0 && !db.Airports.Any(a => a.AirportId == vm.ArrivalAirportId)) ModelState.AddModelError(nameof(vm.ArrivalAirportId), "The selected destination airport does not exist.");
        if (vm.DepartureAirportId > 0 && vm.ArrivalAirportId > 0 && vm.DepartureAirportId != vm.ArrivalAirportId &&
            db.Airports.Where(a => a.AirportId == vm.DepartureAirportId || a.AirportId == vm.ArrivalAirportId).Select(a => a.CountryId).Distinct().Count() == 1)
            ModelState.AddModelError(nameof(vm.ArrivalAirportId), "Departure airport and Destination airport cannot be in the same country.");
        if (vm.FlightCompanyId > 0 && !db.FlightCompanies.Any(c => c.FlightCompanyId == vm.FlightCompanyId)) ModelState.AddModelError(nameof(vm.FlightCompanyId), "The selected flight company does not exist.");
    }

    private void PopulateFlightLists()
    {
        ViewBag.Airports = db.Airports.OrderBy(a => a.AirportName).Select(a => new SelectListItem(a.AirportName, a.AirportId.ToString())).ToList();
        ViewBag.FlightCompanies = db.FlightCompanies.OrderBy(c => c.CompanyName).Select(c => new SelectListItem(c.CompanyName, c.FlightCompanyId.ToString())).ToList();
    }

    private void PopulateAirportCountries() => ViewBag.Countries = db.Countries
        .OrderBy(c => c.CountryName).Select(c => new SelectListItem(c.CountryName, c.CountryId.ToString())).ToList();

    private void EnsureFlightSeats(int flightId)
    {
        if (db.Seats.Any(s => s.FlightId == flightId)) return;
        var seatNumbers = new[] { "A1", "A2", "B1", "B2", "C1", "C2", "D1", "D2", "E1", "E2", "F1", "F2" };
        db.Seats.AddRange(seatNumbers.Select(number => new Seat { FlightId = flightId, SeatNumber = number, SeatAvailability = true }));
        db.SaveChanges();
    }

    private sealed record BatchFlightOperation(string Action, int FlightId, Flight? Flight);
}
