using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using System.Net.Mail;

namespace AirlineSystem.Controllers;

public class AccountController(DB db,
                               Helper hp,
                               IConfiguration config,
                               IWebHostEnvironment en,
                               IMemoryCache cache) : Controller
{
    // GET: Account/Login
    public IActionResult Login()
    {
        return View();
    }

    // POST: Account/Login
    [HttpPost]
    public async Task<IActionResult> Login(LoginVM vm, string? returnURL)
    {
        // (1) Verify Google reCAPTCHA
        string? captchaResponse = Request.Form["g-recaptcha-response"];

        if (string.IsNullOrEmpty(captchaResponse))
        {
            ModelState.AddModelError("", "Please check the 'I'm not a robot' box.");
            return View(vm);
        }

        var secretKey = config["Recaptcha:SecretKey"];
        using var client = new HttpClient();
        var verifyUrl = $"https://www.google.com/recaptcha/api/siteverify?secret={secretKey}&response={captchaResponse}";

        var response = await client.PostAsync(verifyUrl, null);
        if (response.IsSuccessStatusCode)
        {
            var result = await response.Content.ReadFromJsonAsync<RecaptchaResult>();
            if (result == null || !result.Success)
            {
                ModelState.AddModelError("", "CAPTCHA verification failed. Please try again.");
                return View(vm);
            }
        }
        else
        {
            ModelState.AddModelError("", "Unable to verify CAPTCHA at this time.");
            return View(vm);
        }

        // (2) Get user (admin or member) record based on email (PK)
        var u = db.Users.FirstOrDefault(u => u.Email == vm.Email);

        // (3) Check if the account is currently locked out
        if (u != null && u.LockoutEnd.HasValue && u.LockoutEnd.Value > DateTime.Now)
        {
            var remaining = Math.Ceiling((u.LockoutEnd.Value - DateTime.Now).TotalMinutes);
            ModelState.AddModelError("", $"Account temporarily locked. Try again in {remaining} minute(s).");
            return View(vm);
        }

        // (4) Custom validation -> verify password
        if (u == null || !hp.VerifyPassword(u.Hash, vm.Password))
        {
            // User exists but password is incorrect
            if (u != null)
            {
                u.FailedLoginAttempts++;

                // Trigger lockout every 3 failed attempts
                if (u.FailedLoginAttempts >= 3)
                {
                    u.LockoutCount++;
                    // Gradually increase: 5 mins, then 10 mins, 20 mins, etc. (Exponential)
                    double lockoutMinutes = 5 * Math.Pow(2, u.LockoutCount - 1);

                    u.LockoutEnd = DateTime.Now.AddMinutes(lockoutMinutes);
                    u.FailedLoginAttempts = 0; // Reset attempt counter for the next cycle

                    ModelState.AddModelError("", $"Too many failed attempts. Account locked for {lockoutMinutes} minutes.");
                }
                else
                {
                    int attemptsLeft = 3 - u.FailedLoginAttempts;
                    ModelState.AddModelError("", $"Login credentials not matched. {attemptsLeft} attempt(s) remaining.");
                }
                db.SaveChanges();
            }
            else
            {
                // User email doesn't exist
                ModelState.AddModelError("", "Account with the email provided does not exist.");
            }
        }
        else if (u.Status == "Blocked")
        {
            ModelState.AddModelError("", "Your account has been permanently blocked. Please contact the administrator.");
        }

        if (ModelState.IsValid)
        {
            // Reset all lockout tracking upon a successful login
            u!.FailedLoginAttempts = 0;
            u.LockoutCount = 0;
            u.LockoutEnd = null;
            db.SaveChanges();

            TempData["Info"] = "Login successfully.";

            // (3) Sign in
            hp.SignIn(u!.Id, u!.Email, u.Role, vm.RememberMe);

            if (u.Role == "Admin")
            {
                return RedirectToAction("AdminFlightTable", "Admin");
            }

            // (4) Handle return URL
            if (string.IsNullOrEmpty(returnURL))
            {
                return RedirectToAction("Index", "Home");
            }
            return Redirect(returnURL);
        }
        
        return View(vm);
    }

    // GET: Account/LoginSMS
    public IActionResult LoginSMS()
    {
        return View();
    }

    // POST: Account/LoginSMS
    [HttpPost]
    public async Task<IActionResult> LoginSMS(LoginSmsVM vm, string? returnURL)
    {
        var m = db.Members.FirstOrDefault(m => m.PhoneNumber == vm.PhoneNumber);

        if (m == null)
        {
            ModelState.AddModelError("PhoneNumber", "No account found with this phone number.");
        }
        else if (m.Status == "Blocked")
        {
            ModelState.AddModelError("", "Your account has been permanently blocked. Please contact the administrator.");
        }
        else if (m.LockoutEnd.HasValue && m.LockoutEnd.Value > DateTime.Now)
        {
            var remaining = Math.Ceiling((m.LockoutEnd.Value - DateTime.Now).TotalMinutes);
            ModelState.AddModelError("", $"Account temporarily locked. Try again in {remaining} minute(s).");
        }
        else if (ModelState.IsValid("PhoneNumber") && ModelState.IsValid("OtpCode"))
        {
            bool valid = await hp.CheckOTP(vm.PhoneNumber, vm.OtpCode);
            if (!valid)
            {
                ModelState.AddModelError("OtpCode", "Invalid or expired OTP.");
            }
        }

        if (ModelState.IsValid)
        {
            m!.FailedLoginAttempts = 0;
            m.LockoutCount = 0;
            m.LockoutEnd = null;
            db.SaveChanges();
            TempData["Info"] = "Login successfully.";
            hp.SignIn(m.Id, m.Email, m.Role, vm.RememberMe);
            if (string.IsNullOrEmpty(returnURL))
            {
                return RedirectToAction("Index", "Home");
            }
            return Redirect(returnURL);
        }
        return View(vm);
    }

    // POST: Account/SendLoginOtp
    public async Task<IActionResult> SendLoginOtp(string phoneNumber)
    {
        
        if (string.IsNullOrWhiteSpace(phoneNumber))
        {
            return Json(new { success = false, message = "Please enter your phone number." });
        }

        var m = db.Members.FirstOrDefault(m => m.PhoneNumber == phoneNumber);

        if (m == null)
        {
            return Json(new { success = false, message = "No account found with this phone number." });
        }
        if (m.Status == "Blocked")
        {
            return Json(new { success = false, message = "Your account has been blocked. Please contact the administrator." });
        }
        if (m.LockoutEnd.HasValue && m.LockoutEnd.Value > DateTime.Now)
        {
            var remaining = Math.Ceiling((m.LockoutEnd.Value - DateTime.Now).TotalMinutes);
            return Json(new { success = false, message = $"Account temporarily locked. Try again in {remaining} minute(s)." });
        }

        bool sent = await hp.SendOTP(m.PhoneNumber);
        return Json(new { success = sent, message = sent ? "OTP sent!" : "Failed to send SMS." });
    }

    // GET: Account/Logout
    public IActionResult Logout(string? returnURL)
    {
        TempData["Info"] = "Logout successfully.";

        // Sign out
        hp.SignOut();

        return RedirectToAction("Index", "Home");
    }

    // GET: Account/AccessDenied
    public IActionResult AccessDenied(string? returnURL)
    {
        return View();
    }

    // GET: Account/CheckEmail
    public bool CheckEmail(string email)
    {
        return !db.Users.Any(u => u.Email == email);
    }

    // GET: Account/Register
    public IActionResult Register()
    {
        return View();
    }

    // POST: Account/Register
    [HttpPost]
    public async Task<IActionResult> Register(RegisterVM vm)
    {
        if (ModelState.IsValid("PhoneNumber") && db.Members.Any(m => m.PhoneNumber == vm.PhoneNumber))
        {
            ModelState.AddModelError("PhoneNumber", "Phone number has been registered.");
        }

        if (ModelState.IsValid("PhoneNumber") && ModelState.IsValid("OtpCode"))
        {
            bool valid = await hp.CheckOTP(vm.PhoneNumber, vm.OtpCode);
            if (!valid)
            {
                ModelState.AddModelError("OtpCode", "Invalid or expired OTP.");
            }
        }
        if (ModelState.IsValid("Email") &&
            db.Users.Any(u => u.Email == vm.Email))
        {
            ModelState.AddModelError("Email", "Duplicated Email.");
        }

        if (vm.Photo != null && ModelState.IsValid("Photo"))
        {
            var err = hp.ValidatePhoto(vm.Photo);
            if (err != "") ModelState.AddModelError("Photo", err);
        }
        
        if (ModelState.IsValid)
        {
            // Insert member
            db.Members.Add(new()
            {
                Email = vm.Email,
                Hash = hp.HashPassword(vm.Password),
                Name = vm.Name,
                PhotoURL = vm.Photo != null ? hp.SavePhoto(vm.Photo, "photos") : null,
                PhoneNumber = vm.PhoneNumber,
                IC = vm.IC,
                PassportNo = vm.PassportNo,
                PassportExpiry = vm.PassportExpiry,
            });
            db.SaveChanges();

            var loginUrl = Url.Action("Login", "Account", null, Request.Scheme);
            var (sent, _) = await hp.SendWelcomeEmailAsync(vm.Email, vm.Name, loginUrl);

            TempData["Info"] = sent
                ? "Register successfully. A welcome email has been sent. Please login."
                : "Register successfully. Please login.";
            return RedirectToAction("Login");
        }

        return View(vm);
    }

    // POST: Account/SendUpdatePasswordEmail
    [Authorize]
    [HttpPost]
    public IActionResult SendUpdatePasswordEmail()
    {
        var u = db.Users.FirstOrDefault(u => u.Email == User.Identity!.Name);
        if (u == null) return RedirectToAction("Index", "Home");

        string token = Guid.NewGuid().ToString("n");
        cache.Set($"reset_{token}", u.Email, TimeSpan.FromMinutes(15));

        SendResetPasswordEmail(u, token);

        TempData["Info"] = $"A password update link has been sent to {u.Email}.";
        var referer = Request.Headers.Referer.ToString();
        if (!string.IsNullOrEmpty(referer) && Url.IsLocalUrl(new Uri(referer).PathAndQuery))
        {
            return Redirect(referer);
        }
        return RedirectToAction("UpdateProfile");
    }

    // GET: Account/UpdatePassword
    [Authorize]
    public IActionResult UpdatePassword()
    {
        return View();
    }

    // POST: Account/UpdatePassword
    [Authorize]
    [HttpPost]
    public IActionResult UpdatePassword(UpdatePasswordVM vm)
    {
        // Get user (admin or member) record based on email (PK)
        var u = db.Users.FirstOrDefault(u => u.Email == User.Identity!.Name);
        if (u == null) return RedirectToAction("Index", "Home");

        // If current password not matched
        if (!hp.VerifyPassword(u.Hash, vm.Current))
        {
            ModelState.AddModelError("Current", "Current Password not matched.");
        }

        if (ModelState.IsValid)
        {
            // Update user password (hash)
            u.Hash = hp.HashPassword(vm.New);
            db.SaveChanges();

            TempData["Info"] = "Password updated.";
            return RedirectToAction();
        }

        return View();
    }

    // GET: Account/NewPassword?
    public IActionResult NewPassword(string token)
    {
        if (string.IsNullOrEmpty(token) || !cache.TryGetValue($"reset_{token}", out string? _))
        {
            TempData["Info"] = "Reset link is invalid or has expired.";
            return RedirectToAction("Login");
        }
        return View(new NewPasswordVM { Token = token });
    }
    // POST: Account/NewPassword
    [HttpPost]
    public IActionResult NewPassword(NewPasswordVM vm)
    {
        if (!cache.TryGetValue($"reset_{vm.Token}", out string? email))
        {
            TempData["Info"] = "Reset link is invalid or has expired.";
            return RedirectToAction("Login");
        }
        if (ModelState.IsValid)
        {
            var u = db.Users.FirstOrDefault(u => u.Email == email);
            if (u != null)
            {
                u.Hash = hp.HashPassword(vm.New);
                db.SaveChanges();
                cache.Remove($"reset_{vm.Token}");
            }
            TempData["Info"] = "Password reset successfully. Please login.";
            return RedirectToAction("Login");
        }
        return View(vm);
    }

    // GET: Account/UpdateProfile
    [Authorize]
    public IActionResult UpdateProfile()
    {
        // Get user (admin or member) record based on signed-in user's email
        var u = db.Users.FirstOrDefault(u => u.Email == User.Identity!.Name);
        if (u == null) return RedirectToAction("Index", "Home");

        var vm = new UpdateProfileVM
        {
            Email = u.Email,
            Name = u.Name,
        };

        if (u is Member m)
        {
            vm.PhotoURL = vm.RemovePhoto ? null : m.PhotoURL;
            vm.PhoneNumber = m.PhoneNumber;
            vm.IC = m.IC;
            vm.PassportNo = m.PassportNo;
            vm.PassportExpiry = m.PassportExpiry;
            ViewBag.OriginalPhone = m.PhoneNumber;
        }

        return View(vm);
    }

    // POST: Account/SendUpdatePhoneOtp
    [Authorize(Roles = "Member")]
    [HttpPost]
    public async Task<IActionResult> SendUpdatePhoneOtp(string phoneNumber)
    {
        var m = db.Members.FirstOrDefault(m => m.Email == User.Identity!.Name);
        if (m == null) return Json(new { success = false, message = "Account not found." });

        if (m.PhoneNumber == phoneNumber)
        {
            return Json(new { success = false, message = "This is already your current phone number." });
        }

        if (db.Members.Any(x => x.PhoneNumber == phoneNumber && x.Id != m.Id))
        {
            return Json(new { success = false, message = "Phone number has been registered." });
        }

        bool sent = await hp.SendOTP(phoneNumber);
        return Json(new { success = sent, message = sent ? "OTP sent!" : "Failed to send SMS." });
    }

    // POST: Account/UpdateProfile
    [Authorize]
    [HttpPost]
    public async Task<IActionResult> UpdateProfile(UpdateProfileVM vm)
    {
        // Get user (admin or member) record based on email (PK)
        var u = db.Users.FirstOrDefault(u => u.Email == User.Identity!.Name);
        if (u == null) return RedirectToAction("Index", "Home");

        if (u is Member m)
        {
            ViewBag.OriginalPhone = m.PhoneNumber;

            if (string.IsNullOrWhiteSpace(vm.PhoneNumber))
            {
                ModelState.AddModelError("PhoneNumber", "The Phone Number field is required.");
            }
            else if (vm.PhoneNumber != m.PhoneNumber)
            {
                if (db.Members.Any(x => x.PhoneNumber == vm.PhoneNumber && x.Id != m.Id))
                {
                    ModelState.AddModelError("PhoneNumber", "Phone number has been registered.");
                }
                else if (string.IsNullOrWhiteSpace(vm.OtpCode))
                {
                    ModelState.AddModelError("OtpCode", "Please enter the SMS OTP to verify your new phone number.");
                }
                else if (!await hp.CheckOTP(vm.PhoneNumber, vm.OtpCode))
                {
                    ModelState.AddModelError("OtpCode", "Invalid or expired OTP.");
                }
            }

            if (vm.Photo != null)
            {
                var err = hp.ValidatePhoto(vm.Photo);
                if (err != "") ModelState.AddModelError("Photo", err);
            }

            if (ModelState.IsValid)
            {
                m.Name = vm.Name;
                m.PhoneNumber = vm.PhoneNumber!;
                m.IC = vm.IC ?? m.IC;
                m.PassportNo = vm.PassportNo;
                m.PassportExpiry = vm.PassportExpiry;

                if (vm.Photo != null)
                {
                    if (!string.IsNullOrEmpty(m.PhotoURL))
                    {
                        hp.DeletePhoto(m.PhotoURL, "photos");
                    }
                    m.PhotoURL = hp.SavePhoto(vm.Photo, "photos");
                }
                else if (vm.RemovePhoto)
                {
                    if (!string.IsNullOrEmpty(m.PhotoURL))
                    {
                        hp.DeletePhoto(m.PhotoURL, "photos");
                    }
                    m.PhotoURL = null;
                }

                db.SaveChanges();

                TempData["Info"] = "Profile updated.";
                return RedirectToAction();
            }

            vm.PhotoURL = vm.RemovePhoto ? null : m.PhotoURL;
        }
        else
        {
            if (ModelState.IsValid)
            {
                u.Name = vm.Name;
                db.SaveChanges();

                TempData["Info"] = "Profile updated.";
                return RedirectToAction();
            }
        }

        vm.Email = u.Email;
        return View(vm);
    }

    // GET: Account/ResetPassword
    public IActionResult ResetPassword()
    {
        return View();
    }

    // POST: Account/ResetPassword
    [HttpPost]
    public IActionResult ResetPassword(ResetPasswordVM vm)
    {
        var u = db.Users.FirstOrDefault(u => u.Email == vm.Email);

        if (u == null)
        {
            ModelState.AddModelError("Email", "Email not found.");
        }

        if (ModelState.IsValid)
        {
            
            string token = Guid.NewGuid().ToString("n");
            cache.Set($"reset_{token}", u!.Email, TimeSpan.FromMinutes(15));

            SendResetPasswordEmail(u, token);

            TempData["Info"] = "A password reset link has been sent to your email.";
            return RedirectToAction("Login");
        }

        return View();
    }

    [HttpPost]
    public async Task<IActionResult> SendRegisterOtp(string phoneNumber)
    {
        if (db.Members.Any(m => m.PhoneNumber == phoneNumber))
        {
            return Json(new { success = false, message = "Phone number has been registered." });
        }
        // 1. Generate 6-digit OTP
        string otp = Random.Shared.Next(100000, 999999).ToString();

        // 2. Save OTP, phone and expiry (e.g. 5 mins) in Session
        HttpContext.Session.SetString("RegOtp", otp);
        HttpContext.Session.SetString("RegPhone", phoneNumber);
        HttpContext.Session.SetString("RegOtpExpiry", DateTime.Now.AddMinutes(5).ToString("o"));

        // 3. Send SMS
        bool sent = await hp.SendOTP(phoneNumber);
        return Json(new { success = sent, message = sent ? "OTP sent!" : "Failed to send SMS." });
    }

    // GET: Account/Detail
    [Authorize(Roles = "Admin")]
    public IActionResult Detail(int id)
    {
        var model = db.Users.Find(id);

        if (model == null)
        {
            return RedirectToAction("UserManagement", "Admin");
        }

        return View(model);
    }

    // POST: Account/Block
    [HttpPost]
    [Authorize(Roles = "Admin")]
    public IActionResult Block(string email)
    {
        var isMaster = string.Equals(User.Identity?.Name, "a1@gmail.com", StringComparison.OrdinalIgnoreCase);
        var u = db.Users.FirstOrDefault(u => u.Email == email);
        var isTargetMaster = string.Equals(u?.Email, "a1@gmail.com", StringComparison.OrdinalIgnoreCase);

        if (u != null && !isTargetMaster && (u.Role != "Admin" || isMaster))
        {
            u.Status = "Blocked";
            db.SaveChanges();
            TempData["Info"] = $"User {u.Name} has been blocked.";
        }
        return RedirectToAction("UserManagement", "Admin");
    }

    // POST: Account/Unblock
    [HttpPost]
    [Authorize(Roles = "Admin")]
    public IActionResult Unblock(string email)
    {
        var isMaster = string.Equals(User.Identity?.Name, "a1@gmail.com", StringComparison.OrdinalIgnoreCase);
        var u = db.Users.FirstOrDefault(u => u.Email == email);

        if (u != null && (u.Role != "Admin" || isMaster))
        {
            u.Status = null;
            u.LockoutEnd = null;
            u.LockoutCount = 0;
            u.FailedLoginAttempts = 0;
            db.SaveChanges();
            TempData["Info"] = $"User {u.Name} has been unblocked.";
        }

        return RedirectToAction("UserManagement", "Admin");
    }

    private void SendResetPasswordEmail(User u, string token)
    {
        var mail = new MailMessage();
        mail.To.Add(new MailAddress(u.Email, u.Name));
        mail.Subject = "Reset Password";
        mail.IsBodyHtml = true;

        // Generate link to NewPassword page with the secret token
        var url = Url.Action("NewPassword", "Account", new { token }, Request.Scheme);

        var path = u switch
        {
            Admin => Path.Combine(en.WebRootPath, "images", "dreamejet-logo.png"),
            Member m when !string.IsNullOrEmpty(m.PhotoURL) => Path.Combine(en.WebRootPath, "photos", m.PhotoURL),
            _ => "",
        };

        var hasPhoto = !string.IsNullOrEmpty(path) && System.IO.File.Exists(path);
        if (hasPhoto)
        {
            var att = new Attachment(path);
            att.ContentId = "photo";
            mail.Attachments.Add(att);
        }

        var imgHtml = hasPhoto ? "<img src='cid:photo' style='width: 200px; height: 200px; object-fit: contain; border: 1px solid #e2e8f0; border-radius: 8px;'><br>" : "";

        mail.Body = $@"
        {imgHtml}
        <p>Dear {u.Name},</p>
        <p>We received a request to reset your password.</p>
        <p>
            Please click the link below to set a new password (valid for 15 minutes):<br>
            <a href='{url}'>Reset My Password</a>
        </p>
        <p>If you did not request this, you can safely ignore this email.</p>
        <p>From, DreaméJet</p>
    ";

        hp.SendEmail(mail);
    }
}
