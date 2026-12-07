using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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

    private AdminFlightDetailVM CreateAdminFlightDetailVM(Flight flight)
    {
        var vm = new AdminFlightDetailVM
        {
            FlightId = flight.FlightId,
            FlightNumber = flight.FlightNumber,
            FlightCompanyName = flight.FlightCompany.CompanyName,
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
    }

    private void ValidateAdminFlight(AdminFlightDetailVM vm)
    {
        if (vm.DepartureDateTime.HasValue && vm.DepartureDateTime.Value.Date < DateTime.Today)
            ModelState.AddModelError(nameof(vm.DepartureDateTime), "Travel date and time cannot be earlier than today.");
        if (vm.DepartureDateTime.HasValue && vm.ArrivalDateTime.HasValue && vm.ArrivalDateTime <= vm.DepartureDateTime)
            ModelState.AddModelError(nameof(vm.ArrivalDateTime), "Arrival date and time must be after the travel date and time.");
        if (!db.Airports.Any(a => a.AirportId == vm.DepartureAirportId && a.CountryId == vm.DepartureCountryId))
            ModelState.AddModelError(nameof(vm.DepartureAirportId), "Select an airport in the departure country.");
        if (!db.Airports.Any(a => a.AirportId == vm.ArrivalAirportId && a.CountryId == vm.DestinationCountryId))
            ModelState.AddModelError(nameof(vm.ArrivalAirportId), "Select an airport in the destination country.");
        if (vm.DepartureAirportId > 0 && vm.DepartureAirportId == vm.ArrivalAirportId)
            ModelState.AddModelError(nameof(vm.ArrivalAirportId), "Destination airport must be different from the departure airport.");
    }
}
