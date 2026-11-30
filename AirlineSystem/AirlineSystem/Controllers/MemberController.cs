using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using AirlineSystem.Models;

namespace AirlineSystem.Controllers;

public class MemberController(DB db, Helper hp) : Controller
{
    public IActionResult Index()
    {
        return View();
    }

    [Authorize(Roles = "Member")]
    [Route("Support")]
    [Route("Member/Support")]
    public IActionResult Support()
    {
        var memberIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(memberIdStr, out int memberId))
        {
            return RedirectToAction("Login", "Account");
        }

        var member = db.Members.Find(memberId);
        ViewBag.Member = member;

        var messages = db.ChatMessages
            .Where(m => m.MemberId == memberId)
            .OrderBy(m => m.SentAt)
            .ToList();

        return View(messages);
    }

    [Authorize(Roles = "Member")]
    [Route("Rewards")]
    [Route("Member/Rewards")]
    public IActionResult Rewards()
    {
        var memberIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(memberIdStr, out int memberId))
        {
            return RedirectToAction("Login", "Account");
        }

        var member = db.Members
            .Include(m => m.Vouchers)
            .FirstOrDefault(m => m.Id == memberId);

        if (member == null)
        {
            return RedirectToAction("Login", "Account");
        }

        var allVouchers = member.Vouchers.OrderByDescending(v => v.CreatedDate).ToList();
        var activeVouchers = allVouchers.Where(v => !v.IsUsed).ToList();
        var usedVouchers = allVouchers.Where(v => v.IsUsed).ToList();

        var vm = new MemberRewardsVM
        {
            Member = member,
            CurrentPoints = member.RewardPoints,
            ActiveVouchers = activeVouchers,
            UsedVouchers = usedVouchers
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Member")]
    public IActionResult ExchangeVoucher(int pointsCost)
    {
        var memberIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(memberIdStr, out int memberId))
        {
            return RedirectToAction("Login", "Account");
        }

        var member = db.Members.Find(memberId);
        if (member == null)
        {
            return RedirectToAction("Login", "Account");
        }

        // Validate tier: 500 pts = RM 25, 1000 pts = RM 50, 1500 pts = RM 75
        decimal discountAmount = pointsCost switch
        {
            500 => 25m,
            1000 => 50m,
            1500 => 75m,
            _ => 0m
        };

        if (discountAmount == 0m)
        {
            TempData["Error"] = "Invalid voucher redemption tier selected.";
            return RedirectToAction(nameof(Rewards));
        }

        if (member.RewardPoints < pointsCost)
        {
            TempData["Error"] = $"You need {pointsCost} points for this voucher, but you currently have {member.RewardPoints} points.";
            return RedirectToAction(nameof(Rewards));
        }

        // Deduct points
        member.RewardPoints -= pointsCost;

        // Generate voucher code
        string code = $"DJ{((int)discountAmount):00}-" + Guid.NewGuid().ToString("N")[..6].ToUpper();
        var voucher = new Voucher
        {
            Code = code,
            MemberId = member.Id,
            DiscountAmount = discountAmount,
            PointsCost = pointsCost,
            CreatedDate = DateTime.Now,
            IsUsed = false
        };

        db.Vouchers.Add(voucher);
        db.SaveChanges();

        TempData["Info"] = $"🎉 Congratulations! You successfully redeemed a RM {discountAmount:0} voucher! Code: {code}";
        return RedirectToAction(nameof(Rewards));
    }
}
