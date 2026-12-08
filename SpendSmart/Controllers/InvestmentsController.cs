using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;
using SpendSmart.Services;
using SpendSmart.Infrastructure;

namespace SpendSmart.Controllers;

/// <summary>The Investments page. Its forms post to FixedDeposits/RecurringDeposits/StockInvestments/MutualFundSips controllers.</summary>
public sealed class InvestmentsController : InvestmentsControllerBase
{
    public InvestmentsController(SpendSmartDbContext db, ILogger<InvestmentsController> logger, IBalanceService balance)
        : base(db, logger, balance) { }

    // GET: /Investments
    public async Task<IActionResult> Index()
    {
        var currentUserId = User.GetUserId();
        var isAuth = currentUserId.HasValue;

        if (!isAuth)
        {
            // Visitor Mode: no made-up amounts. A visitor has no investments, so show an empty portfolio
            // and a sign-in prompt instead of sample figures that look like real money.
            return View(new InvestmentDashboardViewModel { IsAuthenticated = false });
        }

        var userId = currentUserId!.Value;
        var now = DateTime.Today;
        var startOfMonth = new DateTime(now.Year, now.Month, 1);

        var fds = await _db.FixedDeposits
            .Include(f => f.CashAccount)
            .Where(f => f.UserId == userId)
            .OrderByDescending(f => f.CreatedAt)
            .ToListAsync();

        var rds = await _db.RecurringDeposits
            .Include(r => r.CashAccount)
            .Include(r => r.Installments)
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync();

        var stocksList = await _db.StockInvestments
            .Include(s => s.CashAccount)
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.InvestmentDate)
            .ToListAsync();

        var purchasesList = await _db.StockPurchases
            .Include(p => p.CashAccount)
            .Where(p => p.UserId == userId)
            .OrderByDescending(p => p.PurchaseDate)
            .ToListAsync();

        var salesList = await _db.StockSales
            .Include(s => s.CashAccount)
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.SaleDate)
            .ToListAsync();

        var accounts = await _db.CashAccounts
            .Where(a => a.UserId == userId && a.IsActive)
            .OrderBy(a => a.Name)
            .ToListAsync();

        var sips = await _db.MutualFundSips
            .Include(s => s.CashAccount)
            .Include(s => s.Installments)
            .Include(s => s.Redemptions)
            .Include(s => s.Modifications)
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync();

        bool sipDueUpdated = false;
        foreach (var sip in sips)
        {
            foreach (var inst in sip.Installments.Where(i => i.PaymentStatus == InstallmentStatuses.Scheduled && i.ScheduledDate.Date <= now))
            {
                inst.PaymentStatus = InstallmentStatuses.Due;
                sipDueUpdated = true;
            }
        }
        if (sipDueUpdated) await _db.SaveChangesAsync();

        // Calculate Upcoming RD Installments
        var allInstallments = rds.SelectMany(r => r.Installments).ToList();
        var upcomingInstallments = allInstallments
            .Where(i => i.Status == InstallmentStatuses.Scheduled || i.Status == InstallmentStatuses.Due)
            .OrderBy(i => i.DueDate)
            .Take(6)
            .ToList();

        // Check if any scheduled installments have reached their due date
        foreach (var inst in allInstallments.Where(i => i.Status == InstallmentStatuses.Scheduled && i.DueDate.Date <= now))
        {
            inst.Status = InstallmentStatuses.Due;
        }
        await _db.SaveChangesAsync();

        // Principals
        var fdPrincipal = fds.Where(f => f.Status == DepositStatuses.Active).Sum(f => f.PrincipalAmount);
        var rdPrincipal = rds.Where(r => r.Status == DepositStatuses.Active).Sum(r => r.TotalPrincipalPaid);

        // Group stocks by name across purchases, sales, and holdings
        var allStockNames = stocksList.Select(s => s.StockName.Trim())
            .Union(purchasesList.Select(p => p.StockName.Trim()), StringComparer.OrdinalIgnoreCase)
            .Union(salesList.Select(s => s.StockName.Trim()), StringComparer.OrdinalIgnoreCase)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var stockGroups = new List<StockPortfolioItemViewModel>();
        foreach (var sName in allStockNames)
        {
            var purchases = purchasesList.Where(p => string.Equals(p.StockName.Trim(), sName, StringComparison.OrdinalIgnoreCase)).ToList();
            var sales = salesList.Where(s => string.Equals(s.StockName.Trim(), sName, StringComparison.OrdinalIgnoreCase)).ToList();
            var holding = stocksList.FirstOrDefault(s => string.Equals(s.StockName.Trim(), sName, StringComparison.OrdinalIgnoreCase));

            var remQty = (int)(holding?.Quantity ?? 0m);
            var remCost = holding?.RemainingAmount ?? 0m;
            var avgPrice = remQty > 0 ? Math.Round(remCost / remQty, 2) : (holding?.BuyPrice ?? 0m);
            var totalPurchased = purchases.Count > 0 ? purchases.Sum(p => p.TotalAmount) : (holding?.InvestmentAmount ?? 0m);
            var realisedGL = sales.Sum(s => s.RealisedGainLoss);
            var symbol = holding?.Symbol ?? purchases.FirstOrDefault(p => !string.IsNullOrEmpty(p.Symbol))?.Symbol ?? sales.FirstOrDefault(s => !string.IsNullOrEmpty(s.Symbol))?.Symbol;

            // Estimated value: only if active holdings have an explicitly entered valuation.
            decimal? estimatedVal = null;
            if (remQty > 0 && holding?.CurrentEstimatedValue.HasValue == true)
            {
                estimatedVal = holding.CurrentEstimatedValue.Value;
            }

            string status;
            if (remQty <= 0 && (purchases.Count > 0 || holding != null))
            {
                status = StockHoldingStatuses.FullySold;
            }
            else if (sales.Count > 0)
            {
                status = StockHoldingStatuses.PartiallySold;
            }
            else
            {
                status = StockHoldingStatuses.Active;
            }

            stockGroups.Add(new StockPortfolioItemViewModel
            {
                StockInvestmentId = holding?.Id ?? 0,
                StockName = sName,
                Symbol = symbol,
                RemainingQuantity = remQty,
                AveragePurchasePrice = avgPrice,
                TotalPurchased = totalPurchased,
                RemainingCostBasis = remCost,
                LatestEstimatedValue = estimatedVal,
                RealisedGainLoss = realisedGL,
                PurchaseCount = purchases.Count,
                SaleCount = sales.Count,
                HoldingsStatus = status,
                Purchases = purchases,
                Sales = sales
            });
        }
        stockGroups = stockGroups.OrderByDescending(g => g.RemainingCostBasis).ThenByDescending(g => g.TotalPurchased).ToList();

        var stocksPrincipal = stockGroups.Sum(s => s.RemainingCostBasis);

        // SIP Groups & Allocations
        var sipGroups = new List<SipPortfolioItemViewModel>();
        foreach (var sip in sips)
        {
            var paidCount = sip.Installments.Count(i => i.PaymentStatus == InstallmentStatuses.Paid);
            var realisedGL = sip.Redemptions.Sum(r => r.RealisedProfitLoss);
            sipGroups.Add(new SipPortfolioItemViewModel
            {
                Sip = sip,
                RealisedGainLoss = realisedGL,
                PaidInstallmentsCount = paidCount,
                Installments = sip.Installments.OrderBy(i => i.InstallmentNumber).ToList(),
                Redemptions = sip.Redemptions.OrderByDescending(r => r.RedemptionDate).ToList(),
                Modifications = sip.Modifications.OrderByDescending(m => m.ModificationDate).ToList()
            });
        }

        var sipPrincipal = sips.Where(s => s.Status != SipStatuses.FullyRedeemed).Sum(s => s.RemainingCostBasis);
        var sipValuation = sips.Where(s => s.Status != SipStatuses.FullyRedeemed).Sum(s => s.TotalUnitsHeld * (s.LatestNAV ?? s.AverageCostPerUnit));
        var sipRealisedGL = sips.SelectMany(s => s.Redemptions).Sum(r => r.RealisedProfitLoss);

        var upcomingSipInstallments = sips
            .Where(s => s.Status == SipStatuses.Active)
            .SelectMany(s => s.Installments)
            .Where(i => i.PaymentStatus == InstallmentStatuses.Due || (i.PaymentStatus == InstallmentStatuses.Scheduled && i.ScheduledDate <= now.AddDays(30)))
            .OrderBy(i => i.ScheduledDate)
            .ToList();

        var totalInvested = fdPrincipal + rdPrincipal + stocksPrincipal + sipPrincipal;

        // Current Estimated Value: if stock has manual valuation, use it; else use remaining cost basis
        var stocksValuation = stockGroups.Sum(s => s.LatestEstimatedValue ?? s.RemainingCostBasis);
        var totalCurrentValuation = fdPrincipal + rdPrincipal + stocksValuation + sipValuation;
        var totalRealisedGL = salesList.Sum(s => s.RealisedGainLoss) + sipRealisedGL;

        // Monthly Contributions
        var monthContributions = await _db.Transactions
            .Where(t => t.UserId == userId && t.Type == "Investment" && t.TransactionDate >= startOfMonth && t.TransactionDate < startOfMonth.AddMonths(1))
            .SumAsync(t => (decimal?)t.Amount) ?? 0m;

        var model = new InvestmentDashboardViewModel
        {
            IsAuthenticated = true,
            TotalInvestedPrincipal = totalInvested,
            CurrentEstimatedPortfolioValue = totalCurrentValuation,
            TotalRealisedGainLoss = totalRealisedGL,
            MonthContributions = monthContributions,
            FDPrincipal = fdPrincipal,
            RDPrincipal = rdPrincipal,
            StocksPrincipal = stocksPrincipal,
            SipPrincipal = sipPrincipal,
            SipValuation = sipValuation,
            SipRealisedGainLoss = sipRealisedGL,
            FixedDeposits = fds,
            RecurringDeposits = rds,
            Stocks = stockGroups,
            MutualFundSips = sipGroups,
            UpcomingRDInstallments = upcomingInstallments,
            UpcomingSipInstallments = upcomingSipInstallments,
            AvailableAccounts = accounts
        };

        return View(model);
    }
}
