using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;
using System.Net;
using System.Net.Mail;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Twilio;
using Twilio.Rest.Api.V2010.Account;
using Twilio.Rest.Verify.V2.Service;
using Twilio.Types;

namespace AirlineSystem;

// TODO
public class Helper(IWebHostEnvironment en,
                    IHttpContextAccessor ct,
                    IConfiguration config)
{
    // ------------------------------------------------------------------------
    // Photo Upload
    // ------------------------------------------------------------------------

    public string ValidatePhoto(IFormFile f)
    {
        var reType = new Regex(@"^image\/(jpeg|png)$", RegexOptions.IgnoreCase);
        var reName = new Regex(@"^.+\.(jpeg|jpg|png)$", RegexOptions.IgnoreCase);

        if (!reType.IsMatch(f.ContentType) || !reName.IsMatch(f.FileName))
        {
            return "Only JPG and PNG photo is allowed.";
        }
        else if (f.Length > 1 * 1024 * 1024)
        {
            return "Photo size cannot more than 1MB.";
        }

        return "";
    }

    public string SavePhoto(IFormFile f, string folder)
    {
        var file = Guid.NewGuid().ToString("n") + ".jpg";
        var path = Path.Combine(en.WebRootPath, folder, file);

        var options = new ResizeOptions
        {
            Size = new(200, 200),
            Mode = ResizeMode.Crop,
        };

        using var stream = f.OpenReadStream();
        using var img = SixLabors.ImageSharp.Image.Load(stream);
        img.Mutate(x => x.Resize(options));
        img.Save(path);

        return file;
    }

    public void DeletePhoto(string? file, string folder)
    {
        if (string.IsNullOrWhiteSpace(file)) return;
        file = Path.GetFileName(file);
        var path = Path.Combine(en.WebRootPath, folder, file);
        if (File.Exists(path)) File.Delete(path);
    }



    // ------------------------------------------------------------------------
    // Security Helper Functions
    // ------------------------------------------------------------------------

    private readonly PasswordHasher<object> ph = new();

    public string HashPassword(string password)
    { 
        return ph.HashPassword(0, password);
    }

    public bool VerifyPassword(string hash, string password)
    {
        return ph.VerifyHashedPassword(0, hash, password)
               == PasswordVerificationResult.Success;
    }

    public void SignIn(int id, string email, string role, bool rememberMe)
    {
        // (1) Claim, identity and principal

        List<Claim> claims = 
        [
            new(ClaimTypes.NameIdentifier, id.ToString()),
            new(ClaimTypes.Name, email),
            new(ClaimTypes.Role, role),
        ];

        ClaimsIdentity identity = new(claims, "Cookies");

        ClaimsPrincipal principal = new(identity);

        // (2) Remember me (authentication properties)
        AuthenticationProperties properties = new()
        {
            IsPersistent = rememberMe,
        };

        // (3) Sign in
        ct.HttpContext!.SignInAsync(principal, properties);
    }

    public void SignOut()
    {
        // Sign out
        ct.HttpContext!.SignOutAsync();
    }

    public string RandomPassword()
    {
        string s = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        
        return Random.Shared.GetString(s, 10);
    }
    // ------------------------------------------------------------------------
    // Email Helper Functions
    // ------------------------------------------------------------------------

    public async void SendEmail(MailMessage mail)
    {
        string user = config["Smtp:User"] ?? "";
        string pass = config["Smtp:Pass"] ?? "";
        string name = config["Smtp:Name"] ?? "";
        string host = config["Smtp:Host"] ?? "";
        int port = config.GetValue<int>("Smtp:Port");

        mail.From = new MailAddress(user, name);

        using var smtp = new SmtpClient
        {
            Host = host,
            Port = port,
            EnableSsl = true,
            Credentials = new NetworkCredential(user, pass),
        };

        await smtp.SendMailAsync(mail);
    }

    // ------------------------------------------------------------------------
    // SMS Verification Helper Functions
    // ------------------------------------------------------------------------
    private string FormatPhone(string toPhoneNumber)
    {
        toPhoneNumber = toPhoneNumber.Replace("-", "").Trim();
        if (toPhoneNumber.StartsWith("01"))
        {
            return "+60" + toPhoneNumber.Substring(1);
        }
        if (!toPhoneNumber.StartsWith("+"))
        {
            return "+60" + toPhoneNumber;
        }
        return toPhoneNumber;
    }

    public async Task<bool> SendBookingSmsAsync(string? toPhoneNumber, string trialTemplateId)
    {
        var accountSid = config["Twilio:AccountSid"];
        var authToken = config["Twilio:AuthToken"];
        var fromPhoneNumber = config["Twilio:FromPhoneNumber"];
        if (string.IsNullOrWhiteSpace(toPhoneNumber)
            || string.IsNullOrWhiteSpace(accountSid)
            || string.IsNullOrWhiteSpace(authToken)
            || string.IsNullOrWhiteSpace(fromPhoneNumber))
            return false;

        try
        {
            TwilioClient.Init(accountSid, authToken);
            await MessageResource.CreateAsync(
                body: trialTemplateId,
                from: new PhoneNumber(fromPhoneNumber),
                to: new PhoneNumber(FormatPhone(toPhoneNumber)));
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine("TWILIO BOOKING SMS ERROR: " + ex.Message);
            return false;
        }
    }

    public async Task<bool> SendOTP(string toPhoneNumber)
    {
        try
        {
            TwilioClient.Init(config["Twilio:AccountSid"], config["Twilio:AuthToken"]);

            var verification = await VerificationResource.CreateAsync(
                to: FormatPhone(toPhoneNumber),
                channel: "sms",
                pathServiceSid: config["Twilio:VerifyServiceSid"]
            );

            return verification.Status == "pending";
        }
        catch (Exception ex)
        {
            Console.WriteLine("TWILIO ERROR: " + ex.Message);
            return false;
        }
    }

    public async Task<bool> CheckOTP(string toPhoneNumber, string code)
    {
        try
        {
            TwilioClient.Init(config["Twilio:AccountSid"], config["Twilio:AuthToken"]);

            var check = await VerificationCheckResource.CreateAsync(
                to: FormatPhone(toPhoneNumber),
                code: code.Trim(),
                pathServiceSid: config["Twilio:VerifyServiceSid"]
            );

            return check.Status == "approved";
        }
        catch (Exception ex)
        {
            Console.WriteLine("TWILIO ERROR: " + ex.Message);
            return false;
        }
    }

    // ------------------------------------------------------------------------
    // Booking Listing Helper
    // ------------------------------------------------------------------------

    public BookingListVM BuildBookingListVM(
        IQueryable<Booking> baseQuery,
        string? searchReference,
        string? statusFilter,
        string? sortBy,
        string? sortDirection,
        int page,
        bool isAdmin,
        int pageSize = 10)
    {
        searchReference = searchReference?.Trim() ?? "";
        statusFilter = statusFilter is "Confirmed" or "Cancelled" ? statusFilter : "";
        sortBy = sortBy is "Reference" or "Status" or "Amount" ? sortBy : "BookingDate";
        sortDirection = sortDirection == "asc" ? "asc" : "desc";

        var query = baseQuery.AsNoTracking()
            .Include(b => b.Member)
            .Include(b => b.Flight).ThenInclude(f => f.FlightCompany)
            .Include(b => b.Flight).ThenInclude(f => f.DepartureAirport)
            .Include(b => b.Flight).ThenInclude(f => f.ArrivalAirport)
            .Include(b => b.BookingPassengers)
            .Include(b => b.Payment)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(searchReference))
            query = query.Where(b => b.BookingReference.Contains(searchReference));
        if (!string.IsNullOrWhiteSpace(statusFilter))
            query = query.Where(b => b.BookingStatus == statusFilter);

        var totalCount = query.Count();
        var pageCount = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        page = Math.Clamp(page, 1, pageCount);

        IOrderedQueryable<Booking> ordered = sortBy switch
        {
            "Reference" => sortDirection == "asc"
                ? query.OrderBy(b => b.BookingReference)
                : query.OrderByDescending(b => b.BookingReference),
            "Status" => sortDirection == "asc"
                ? query.OrderBy(b => b.BookingStatus)
                : query.OrderByDescending(b => b.BookingStatus),
            "Amount" => sortDirection == "asc"
                ? query.OrderBy(b => b.Payment != null ? b.Payment.Amount : 0m)
                : query.OrderByDescending(b => b.Payment != null ? b.Payment.Amount : 0m),
            _ => sortDirection == "asc"
                ? query.OrderBy(b => b.BookingDate)
                : query.OrderByDescending(b => b.BookingDate)
        };

        return new BookingListVM
        {
            Bookings = ordered.ThenByDescending(b => b.BookingId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList(),
            SearchReference = searchReference,
            StatusFilter = statusFilter,
            SortBy = sortBy,
            SortDirection = sortDirection,
            Page = page,
            PageCount = pageCount,
            TotalCount = totalCount,
            IsAdmin = isAdmin
        };
    }

    // ------------------------------------------------------------------------
    // Receipt PDF & Booking Email Helpers
    // ------------------------------------------------------------------------

    public byte[] GenerateBookingReceiptPdf(Booking booking)
    {
        var logoPath = Path.Combine(en.WebRootPath, "images", "dreamejet-logo.png");
        var hasLogo = File.Exists(logoPath);
        var isCancelled = booking.BookingStatus == "Cancelled";
        var bookingTotalBeforeDiscount = booking.BookingPassengers.Sum(bp => bp.PassengerFare);
        var paymentAmount = booking.Payment?.Amount;
        var voucherDiscount = paymentAmount.HasValue
            ? Math.Max(0m, bookingTotalBeforeDiscount - paymentAmount.Value)
            : 0m;

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(32);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontSize(10).FontColor("#1e293b"));

                page.Header().Column(col =>
                {
                    col.Item().Row(row =>
                    {
                        row.RelativeItem().Column(left =>
                        {
                            if (hasLogo)
                            {
                                left.Item().Height(42).Image(logoPath).FitHeight();
                            }
                            else
                            {
                                left.Item().Text("DreaméJet").FontSize(22).Bold().FontColor("#3a8ef6");
                            }
                            left.Item().PaddingTop(4).Text("OFFICIAL FLIGHT RECEIPT").FontSize(9).Bold().FontColor("#64748b");
                        });

                        row.ConstantItem(180).AlignRight().Column(right =>
                        {
                            right.Item().AlignRight().Text("BOOKING REFERENCE").FontSize(8).Bold().FontColor("#64748b");
                            right.Item().AlignRight().Text(booking.BookingReference).FontSize(20).Bold().FontColor("#1e293b");
                            right.Item().AlignRight().PaddingTop(2)
                                .Text(booking.BookingStatus.ToUpper())
                                .FontSize(9).Bold()
                                .FontColor(isCancelled ? "#64748b" : "#16a34a");
                        });
                    });

                    col.Item().PaddingTop(10).LineHorizontal(1.5f).LineColor("#e2e8f0");
                });

                page.Content().PaddingVertical(16).Column(col =>
                {
                    col.Spacing(14);

                    // Booking metadata
                    col.Item().Background("#f8fafc").Border(1).BorderColor("#e2e8f0").Padding(12).Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text("PASSENGER ACCOUNT").FontSize(8).Bold().FontColor("#64748b");
                            c.Item().PaddingTop(2).Text(booking.Member?.Name ?? "Valued Member").Bold();
                            if (!string.IsNullOrWhiteSpace(booking.Member?.Email))
                                c.Item().Text(booking.Member.Email).FontSize(9).FontColor("#64748b");
                        });
                        row.RelativeItem().AlignRight().Column(c =>
                        {
                            c.Item().AlignRight().Text("BOOKING DATE").FontSize(8).Bold().FontColor("#64748b");
                            c.Item().AlignRight().PaddingTop(2).Text(booking.BookingDate.ToString("dd MMM yyyy, h:mm tt")).Bold();
                            c.Item().AlignRight().Text($"{booking.Flight.FlightCompany.CompanyName} · {booking.Flight.FlightNumber}").FontSize(9).FontColor("#64748b");
                        });
                    });

                    // Flight Itinerary
                    col.Item().Column(sec =>
                    {
                        sec.Item().PaddingBottom(6).Text("Flight Itinerary").FontSize(12).Bold().FontColor("#1e293b");
                        sec.Item().Border(1).BorderColor("#e2e8f0").Padding(14).Row(row =>
                        {
                            row.RelativeItem().Column(dep =>
                            {
                                dep.Item().Text("DEPARTURE").FontSize(8).Bold().FontColor("#3a8ef6");
                                dep.Item().PaddingTop(3).Text(booking.Flight.DepartureAirport.AirportName).FontSize(11).Bold();
                                dep.Item().PaddingTop(2).Text(booking.Flight.DepartureTime.ToString("ddd, dd MMM yyyy, h:mm tt")).FontSize(9).Bold().FontColor("#3a8ef6");
                            });

                            row.ConstantItem(50).AlignMiddle().AlignCenter()
                                .Text("→").FontSize(18).Bold().FontColor("#ff6b9d");

                            row.RelativeItem().AlignRight().Column(arr =>
                            {
                                arr.Item().AlignRight().Text("ARRIVAL").FontSize(8).Bold().FontColor("#ff6b9d");
                                arr.Item().AlignRight().PaddingTop(3).Text(booking.Flight.ArrivalAirport.AirportName).FontSize(11).Bold();
                                arr.Item().AlignRight().PaddingTop(2).Text(booking.Flight.ArrivalTime.ToString("ddd, dd MMM yyyy, h:mm tt")).FontSize(9).Bold().FontColor("#ff6b9d");
                            });
                        });
                    });

                    // Passengers table
                    col.Item().Column(sec =>
                    {
                        sec.Item().PaddingBottom(6).Text($"Passengers & Seats ({booking.BookingPassengers.Count})").FontSize(12).Bold().FontColor("#1e293b");
                        sec.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.RelativeColumn(3);
                                cols.RelativeColumn(2);
                                cols.RelativeColumn(1);
                                cols.RelativeColumn(2);
                                cols.RelativeColumn(1.5f);
                            });

                            table.Header(header =>
                            {
                                header.Cell().Background("#f8fafc").BorderBottom(1).BorderColor("#e2e8f0").Padding(8).Text("PASSENGER").FontSize(8).Bold().FontColor("#64748b");
                                header.Cell().Background("#f8fafc").BorderBottom(1).BorderColor("#e2e8f0").Padding(8).Text("PASSPORT").FontSize(8).Bold().FontColor("#64748b");
                                header.Cell().Background("#f8fafc").BorderBottom(1).BorderColor("#e2e8f0").Padding(8).AlignCenter().Text("SEAT").FontSize(8).Bold().FontColor("#64748b");
                                header.Cell().Background("#f8fafc").BorderBottom(1).BorderColor("#e2e8f0").Padding(8).Text("MEAL").FontSize(8).Bold().FontColor("#64748b");
                                header.Cell().Background("#f8fafc").BorderBottom(1).BorderColor("#e2e8f0").Padding(8).AlignRight().Text("FARE").FontSize(8).Bold().FontColor("#64748b");
                            });

                            foreach (var bp in booking.BookingPassengers)
                            {
                                table.Cell().BorderBottom(1).BorderColor("#f1f5f9").Padding(8).Column(p =>
                                {
                                    p.Item().Text(bp.Passenger.Name).Bold();
                                    p.Item().Text(bp.Passenger.Gender).FontSize(8).FontColor("#64748b");
                                });
                                table.Cell().BorderBottom(1).BorderColor("#f1f5f9").Padding(8).AlignMiddle().Text(bp.Passenger.PassportNumber);
                                table.Cell().BorderBottom(1).BorderColor("#f1f5f9").Padding(8).AlignMiddle().AlignCenter().Text(bp.Seat.SeatNumber).Bold().FontColor("#3a8ef6");
                                table.Cell().BorderBottom(1).BorderColor("#f1f5f9").Padding(8).AlignMiddle().Text(bp.Meal?.MealName ?? "No Meal").FontColor(bp.Meal != null ? "#ff6b9d" : "#94a3b8");
                                table.Cell().BorderBottom(1).BorderColor("#f1f5f9").Padding(8).AlignMiddle().AlignRight().Text($"RM {bp.PassengerFare:N2}").Bold();
                            }
                        });
                    });

                    // Payment Summary
                    col.Item().Background("#eff6ff").Border(1).BorderColor("#bfdbfe").Padding(14).Row(row =>
                    {
                        row.RelativeItem().Column(p =>
                        {
                            p.Item().Text("PAYMENT STATUS").FontSize(8).Bold().FontColor("#64748b");
                            if (booking.Payment != null)
                            {
                                p.Item().PaddingTop(2).Text("Paid Successfully").FontSize(11).Bold().FontColor("#16a34a");
                                p.Item().Text($"Paid on {booking.Payment.PaymentDate:dd MMM yyyy, h:mm tt}").FontSize(9).FontColor("#64748b");
                            }
                            else
                            {
                                p.Item().PaddingTop(2).Text("Pending / Unavailable").FontColor("#64748b");
                            }
                        });
                        row.RelativeItem().AlignRight().Column(p =>
                        {
                            if (voucherDiscount > 0)
                                p.Item().AlignRight().PaddingBottom(3).Text($"Voucher discount: - RM {voucherDiscount:N2}").FontSize(9).Bold().FontColor("#16a34a");
                            p.Item().AlignRight().Text("TOTAL PAID").FontSize(8).Bold().FontColor("#64748b");
                            p.Item().AlignRight().PaddingTop(2).Text($"RM {(booking.Payment?.Amount ?? 0m):N2}").FontSize(18).Bold().FontColor("#3a8ef6");
                        });
                    });
                });

                page.Footer().AlignCenter().Column(f =>
                {
                    f.Item().LineHorizontal(1).LineColor("#e2e8f0");
                    f.Item().PaddingTop(8).AlignCenter()
                        .Text($"Thank you for flying with DreaméJet · Generated on {DateTime.Now:dd MMM yyyy, h:mm tt}")
                        .FontSize(8).FontColor("#94a3b8");
                });
            });
        });

        return document.GeneratePdf();
    }

    private async Task<(bool Ok, string? Error)> SendSmtpAsync(MailMessage mail)
    {
        string user = config["Smtp:User"] ?? "";
        string pass = config["Smtp:Pass"] ?? "";
        string name = config["Smtp:Name"] ?? "DreaméJet";
        string host = config["Smtp:Host"] ?? "smtp.gmail.com";
        int port = config.GetValue<int>("Smtp:Port", 587);

        if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(pass))
        {
            return (false, "Email sender account (Smtp:User / Smtp:Pass) is not configured yet.");
        }

        try
        {
            mail.From = new MailAddress(user, name);

            using var smtp = new SmtpClient
            {
                Host = host,
                Port = port,
                EnableSsl = true,
                Credentials = new NetworkCredential(user, pass)
            };

            await smtp.SendMailAsync(mail);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, $"Failed to send email: {ex.Message}");
        }
    }

    public async Task<(bool Ok, string? Error)> SendWelcomeEmailAsync(string recipientEmail, string memberName, string? loginUrl = null)
    {
        if (string.IsNullOrWhiteSpace(recipientEmail))
        {
            return (false, "Recipient email is required.");
        }

        using var mail = new MailMessage();
        mail.To.Add(recipientEmail.Trim());
        mail.Subject = "Welcome to DreaméJet!";
        mail.IsBodyHtml = true;

        var safeName = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(memberName) ? "Valued Member" : memberName.Trim());
        var safeEmail = WebUtility.HtmlEncode(recipientEmail.Trim());
        var loginButtonHtml = !string.IsNullOrWhiteSpace(loginUrl)
            ? $@"<div style='margin: 20px 0; text-align: center;'>
                    <a href='{WebUtility.HtmlEncode(loginUrl)}' style='display: inline-block; background: #3a8ef6; color: #ffffff; text-decoration: none; padding: 10px 22px; border-radius: 6px; font-weight: bold; font-size: 14px;'>Log In to DreaméJet</a>
                </div>"
            : "";

        mail.Body = $@"
            <div style='font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; border: 1px solid #e2e8f0; border-radius: 10px; overflow: hidden; color: #1e293b;'>
                <div style='background: #3a8ef6; color: #ffffff; padding: 20px 24px;'>
                    <h2 style='margin: 0; font-size: 20px;'>Welcome to DreaméJet!</h2>
                    <p style='margin: 6px 0 0; font-size: 13px; opacity: 0.92;'>Your member account is ready</p>
                </div>
                <div style='padding: 20px 24px; line-height: 1.6;'>
                    <p style='margin-top: 0;'>Hi {safeName},</p>
                    <p>Thank you for registering with <strong>DreaméJet</strong>. Your account (<strong>{safeEmail}</strong>) has been created successfully.</p>
                    <p>You can now sign in to search flights, manage your bookings, and enjoy member rewards.</p>
                    {loginButtonHtml}
                    <p style='margin-bottom: 0; font-size: 13px; color: #64748b;'>If you did not create this account, please ignore this email or contact our support team.</p>
                </div>
                <div style='background: #f8fafc; padding: 12px 24px; font-size: 12px; color: #94a3b8; text-align: center; border-top: 1px solid #e2e8f0;'>
                    DreaméJet Airlines · Thank you for flying with us
                </div>
            </div>";

        return await SendSmtpAsync(mail);
    }

    public async Task<(bool Ok, string? Error)> SendBookingReceiptEmailAsync(Booking booking, string recipientEmail, byte[]? pdfBytes = null)
    {
        using var mail = new MailMessage();
        mail.To.Add(recipientEmail.Trim());
        mail.Subject = $"DreaméJet Booking Receipt - #{booking.BookingReference}";
        mail.IsBodyHtml = true;

        var passengerRows = new StringBuilder();
        foreach (var bp in booking.BookingPassengers)
        {
            var pName = WebUtility.HtmlEncode(bp.Passenger.Name);
            var seat = WebUtility.HtmlEncode(bp.Seat.SeatNumber);
            var meal = WebUtility.HtmlEncode(bp.Meal?.MealName ?? "No meal");
            passengerRows.Append($@"
                    <tr>
                        <td style='padding: 8px 10px; border-bottom: 1px solid #f1f5f9;'><strong>{pName}</strong></td>
                        <td style='padding: 8px 10px; border-bottom: 1px solid #f1f5f9; color: #3a8ef6; font-weight: bold;'>{seat}</td>
                        <td style='padding: 8px 10px; border-bottom: 1px solid #f1f5f9;'>{meal}</td>
                        <td style='padding: 8px 10px; border-bottom: 1px solid #f1f5f9; text-align: right;'>RM {bp.PassengerFare:N2}</td>
                    </tr>");
        }

            var depAirport = WebUtility.HtmlEncode(booking.Flight.DepartureAirport.AirportName);
            var arrAirport = WebUtility.HtmlEncode(booking.Flight.ArrivalAirport.AirportName);
            var airline = WebUtility.HtmlEncode($"{booking.Flight.FlightCompany.CompanyName} {booking.Flight.FlightNumber}");
            var memberName = WebUtility.HtmlEncode(booking.Member?.Name ?? "Valued Member");
            var totalPaid = booking.Payment?.Amount ?? 0m;
            var bookingTotalBeforeDiscount = booking.BookingPassengers.Sum(bp => bp.PassengerFare);
            var voucherDiscount = booking.Payment != null
                ? Math.Max(0m, bookingTotalBeforeDiscount - totalPaid)
                : 0m;
            var voucherDiscountLine = voucherDiscount > 0
                ? $"<div style='margin-bottom: 5px; color: #16a34a; font-weight: bold;'>Voucher discount: - RM {voucherDiscount:N2}</div>"
                : "";

        var depAirport = WebUtility.HtmlEncode(booking.Flight.DepartureAirport.AirportName);
        var arrAirport = WebUtility.HtmlEncode(booking.Flight.ArrivalAirport.AirportName);
        var airline = WebUtility.HtmlEncode($"{booking.Flight.FlightCompany.CompanyName} {booking.Flight.FlightNumber}");
        var memberName = WebUtility.HtmlEncode(booking.Member?.Name ?? "Valued Member");
        var totalPaid = booking.Payment?.Amount ?? 0m;


        mail.Body = $@"
                <div style='font-family: Arial, sans-serif; max-width: 640px; margin: 0 auto; border: 1px solid #e2e8f0; border-radius: 10px; overflow: hidden; color: #1e293b;'>
                    <div style='background: #3a8ef6; color: #ffffff; padding: 20px 24px;'>
                        <h2 style='margin: 0; font-size: 20px;'>DreaméJet Flight Receipt</h2>
                        <p style='margin: 6px 0 0; font-size: 13px; opacity: 0.92;'>Booking Reference: <strong>{WebUtility.HtmlEncode(booking.BookingReference)}</strong></p>
                    </div>
                    <div style='padding: 20px 24px;'>
                        <p style='margin-top: 0;'>Hi {memberName},</p>
                        <p>Thank you for booking with DreaméJet! Here are your flight booking details{(pdfBytes != null ? " (your PDF receipt is attached)" : "")}:</p>
                        <div style='background: #f8fafc; border: 1px solid #e2e8f0; border-radius: 8px; padding: 14px; margin: 16px 0;'>
                            <div style='font-size: 13px; color: #64748b; margin-bottom: 8px;'><strong>{airline}</strong></div>
                            <div><strong style='color: #3a8ef6;'>Departure:</strong> {depAirport} ({booking.Flight.DepartureTime:ddd, dd MMM yyyy, h:mm tt})</div>
                            <div style='margin-top: 6px;'><strong style='color: #ff6b9d;'>Arrival:</strong> {arrAirport} ({booking.Flight.ArrivalTime:ddd, dd MMM yyyy, h:mm tt})</div>
                        </div>
                        <table style='width: 100%; border-collapse: collapse; font-size: 13px; margin: 16px 0;'>
                            <thead>
                                <tr style='background: #f8fafc; color: #64748b; text-align: left;'>
                                    <th style='padding: 8px 10px;'>Passenger</th>
                                    <th style='padding: 8px 10px;'>Seat</th>
                                    <th style='padding: 8px 10px;'>Meal</th>
                                    <th style='padding: 8px 10px; text-align: right;'>Fare</th>
                                </tr>
                            </thead>
                            <tbody>{passengerRows}</tbody>
                        </table>
                        <div style='background: #eff6ff; border: 1px solid #bfdbfe; border-radius: 8px; padding: 12px 16px; text-align: right;'>
                            {voucherDiscountLine}
                            <span style='font-size: 12px; color: #64748b; font-weight: bold;'>TOTAL PAID: </span>
                            <strong style='font-size: 18px; color: #3a8ef6;'>RM {totalPaid:N2}</strong>
                        </div>
                    </div>
                    <div style='background: #f8fafc; padding: 12px 24px; font-size: 12px; color: #94a3b8; text-align: center; border-top: 1px solid #e2e8f0;'>
                        DreaméJet Airlines · Thank you for flying with us
                    </div>
                </div>";

        if (pdfBytes != null && pdfBytes.Length > 0)
        {
            var pdfStream = new MemoryStream(pdfBytes);
            mail.Attachments.Add(new Attachment(pdfStream, $"DreamJet-Receipt-{booking.BookingReference}.pdf", "application/pdf"));
        }

        return await SendSmtpAsync(mail);
    }
}
