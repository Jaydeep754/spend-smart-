using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Infrastructure;
using SpendSmart.Models;
using SpendSmart.Services;

namespace SpendSmart.Controllers;

/// <summary>Stock buy/sell/edit actions. Posts keep their old /Investments/... URLs; every action redirects back to the Investments page.</summary>
[Route("Investments/[action]/{id?}")]
public sealed class StockInvestmentsController : InvestmentsControllerBase
{
    public StockInvestmentsController(SpendSmartDbContext db, ILogger<StockInvestmentsController> logger, IBalanceService balance)
        : base(db, logger, balance) { }

    // POST: /Investments/CreateStock (Buy Stock)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateStock(CreateStockInvestmentViewModel newStock)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            TempData["Error"] = "Visitors cannot buy stocks. Please log in first.";
            return RedirectToInvestments();
        }

        var userId = currentUserId.Value;

        // 1. Validation
        if (string.IsNullOrWhiteSpace(newStock.StockName))
        {
            ModelState.AddModelError(nameof(newStock.StockName), "Stock name is required.");
        }

        if (newStock.BuyPrice <= 0)
        {
            ModelState.AddModelError(nameof(newStock.BuyPrice), "Purchase price must be greater than zero.");
        }

        if (newStock.Quantity <= 0)
        {
            ModelState.AddModelError(nameof(newStock.Quantity), "Quantity must be a positive whole number.");
        }

        if (newStock.InvestmentDate == default || newStock.InvestmentDate == DateTime.MinValue)
        {
            ModelState.AddModelError(nameof(newStock.InvestmentDate), "Purchase date is required.");
        }

        var account = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == newStock.CashAccountId && a.UserId == userId && a.IsActive);
        if (account is null)
        {
            ModelState.AddModelError(nameof(newStock.CashAccountId), "Please select a valid bank/cash account.");
        }

        // 2. Server-side calculation: Total Purchase Amount = Purchase Price * Quantity
        var totalPurchaseAmount = Math.Round(newStock.BuyPrice * newStock.Quantity, 2);
        newStock.InvestmentAmount = totalPurchaseAmount;

        // 3. Balance Check with exact friendly exception message
        if (account is not null)
        {
            var availableCash = await GetAvailableBalanceAsync(userId, account.Id, account.OpeningBalance);
            if (availableCash < totalPurchaseAmount)
            {
                ModelState.AddModelError(nameof(newStock.InvestmentAmount),
                    $"Insufficient balance. Available: ₹{availableCash:N2}; required: ₹{totalPurchaseAmount:N2}.");
            }
        }

        // 4. Duplicate submission checks
        if (!string.IsNullOrWhiteSpace(newStock.ClientRequestId))
        {
            var isDuplicateId = await _db.StockPurchases.AnyAsync(p => p.UserId == userId && p.ClientRequestId == newStock.ClientRequestId.Trim());
            if (isDuplicateId)
            {
                TempData["Error"] = "This transaction has already been processed.";
                return RedirectToInvestments();
            }
        }

        var cleanName = (newStock.StockName ?? "").Trim();
        var cleanSymbol = string.IsNullOrWhiteSpace(newStock.Symbol) ? null : newStock.Symbol.Trim().ToUpperInvariant();

        var recentCutoff = DateTime.UtcNow.AddSeconds(-4);
        var isRapidDuplicate = await _db.StockPurchases.AnyAsync(p =>
            p.UserId == userId &&
            p.StockName.ToLower() == cleanName.ToLower() &&
            p.Quantity == newStock.Quantity &&
            p.PurchasePrice == newStock.BuyPrice &&
            p.CashAccountId == newStock.CashAccountId &&
            p.CreatedAt >= recentCutoff);

        if (isRapidDuplicate)
        {
            TempData["Error"] = "This transaction has already been processed.";
            return RedirectToInvestments();
        }

        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage ?? "Please verify the stock form fields.";
            return RedirectToInvestments();
        }

        var investmentCategory = await GetOrCreateInvestmentCategoryAsync();

        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            var txDesc = string.IsNullOrEmpty(cleanSymbol)
                ? $"Stock Purchase: {cleanName}"
                : $"Stock Purchase: {cleanName} ({cleanSymbol})";

            // 1. Deduct total purchase amount from selected account (Type = "Investment")
            var stockTx = new Transaction
            {
                UserId = userId,
                CashAccountId = account!.Id,
                CategoryId = investmentCategory.Id,
                Type = "Investment",
                Amount = totalPurchaseAmount,
                Description = txDesc,
                Remarks = $"Purchased {newStock.Quantity} shares of {cleanName} at ₹{newStock.BuyPrice:N2}/share. Total: ₹{totalPurchaseAmount:N2}. Funded from {account.Name}. {newStock.Notes?.Trim()}",
                TransactionDate = newStock.InvestmentDate
            };
            _db.Transactions.Add(stockTx);
            await _db.SaveChangesAsync();

            // 2. Add shares and purchase cost to existing holding or create new holding
            var existingHolding = await _db.StockInvestments
                .FirstOrDefaultAsync(s => s.UserId == userId && s.StockName.ToLower() == cleanName.ToLower());

            StockInvestment holding;
            if (existingHolding is not null)
            {
                holding = existingHolding;
                var prevQty = (int)(holding.Quantity ?? 0m);
                var prevCost = holding.RemainingAmount ?? holding.InvestmentAmount;

                var newQty = prevQty + newStock.Quantity;
                var newCost = prevCost + totalPurchaseAmount;
                var weightedAvgPrice = newQty > 0 ? Math.Round(newCost / newQty, 4) : newStock.BuyPrice;

                holding.Quantity = newQty;
                holding.RemainingAmount = newCost;
                holding.BuyPrice = weightedAvgPrice;
                holding.InvestmentAmount += totalPurchaseAmount;
                holding.Status = StockHoldingStatuses.Active;
                if (string.IsNullOrEmpty(holding.Symbol) && !string.IsNullOrEmpty(cleanSymbol))
                {
                    holding.Symbol = cleanSymbol;
                }
                holding.UpdatedAt = DateTime.UtcNow;
                if (holding.FundingTransactionId == null)
                {
                    holding.FundingTransactionId = stockTx.Id;
                }
            }
            else
            {
                holding = new StockInvestment
                {
                    UserId = userId,
                    StockName = cleanName,
                    Symbol = cleanSymbol,
                    Quantity = newStock.Quantity,
                    BuyPrice = newStock.BuyPrice,
                    InvestmentAmount = totalPurchaseAmount,
                    RemainingAmount = totalPurchaseAmount,
                    Status = StockHoldingStatuses.Active,
                    InvestmentDate = newStock.InvestmentDate,
                    CashAccountId = account.Id,
                    CurrentEstimatedValue = null,
                    Notes = newStock.Notes?.Trim(),
                    CreatedAt = DateTime.UtcNow,
                    FundingTransactionId = stockTx.Id
                };
                _db.StockInvestments.Add(holding);
                await _db.SaveChangesAsync();
            }

            // 3. Save purchase transaction and history in StockPurchases
            var purchase = new StockPurchase
            {
                UserId = userId,
                StockInvestmentId = holding.Id,
                StockName = cleanName,
                Symbol = cleanSymbol ?? holding.Symbol,
                Quantity = newStock.Quantity,
                PurchasePrice = newStock.BuyPrice,
                TotalAmount = totalPurchaseAmount,
                PurchaseDate = newStock.InvestmentDate,
                CashAccountId = account.Id,
                TransactionId = stockTx.Id,
                ClientRequestId = newStock.ClientRequestId?.Trim(),
                Notes = newStock.Notes?.Trim(),
                CreatedAt = DateTime.UtcNow
            };
            _db.StockPurchases.Add(purchase);
            await _db.SaveChangesAsync();

            await dbTx.CommitAsync();
            TempData["Success"] = $"Purchased {newStock.Quantity} shares of '{cleanName}' for ₹{totalPurchaseAmount:N2} successfully!";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to record stock purchase for user {UserId}", userId);
            TempData["Error"] = "Failed to record stock purchase. No funds were debited.";
        }

        return RedirectToInvestments();
    }

    // POST: /Investments/SellStock (Sell Stock)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SellStock(SellStockViewModel model)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();

        var userId = currentUserId.Value;

        // Validation: Selling price must be greater than zero
        if (model.SalePrice <= 0)
        {
            ModelState.AddModelError(nameof(model.SalePrice), "Selling price must be greater than zero.");
        }

        // Validation: Quantity must be a positive whole number
        if (model.QuantitySold <= 0)
        {
            ModelState.AddModelError(nameof(model.QuantitySold), "Quantity must be a positive whole number.");
        }

        var stock = await _db.StockInvestments
            .Include(s => s.CashAccount)
            .SingleOrDefaultAsync(s => s.Id == model.StockInvestmentId && s.UserId == userId);

        if (stock is null)
        {
            TempData["Error"] = "Stock holding not found or does not belong to your account.";
            return RedirectToInvestments();
        }

        var availableShares = (int)(stock.Quantity ?? 0m);
        var remainingCostBasis = stock.RemainingAmount ?? stock.InvestmentAmount;

        // Validation: Quantity sold cannot exceed available shares
        if (model.QuantitySold > availableShares)
        {
            ModelState.AddModelError(nameof(model.QuantitySold),
                $"Insufficient shares. Available: {availableShares}; requested: {model.QuantitySold}.");
        }

        var account = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == model.CashAccountId && a.UserId == userId && a.IsActive);
        if (account is null)
        {
            ModelState.AddModelError(nameof(model.CashAccountId), "Please select a valid destination cash/bank account.");
        }

        // Duplicate checks
        if (!string.IsNullOrWhiteSpace(model.ClientRequestId))
        {
            var isDuplicateId = await _db.StockSales.AnyAsync(s => s.UserId == userId && s.ClientRequestId == model.ClientRequestId.Trim());
            if (isDuplicateId)
            {
                TempData["Error"] = "This transaction has already been processed.";
                return RedirectToInvestments();
            }
        }

        var recentCutoff = DateTime.UtcNow.AddSeconds(-4);
        var isRapidDuplicate = await _db.StockSales.AnyAsync(s =>
            s.UserId == userId &&
            s.StockInvestmentId == stock.Id &&
            s.QuantitySold == model.QuantitySold &&
            s.SalePrice == model.SalePrice &&
            s.CashAccountId == model.CashAccountId &&
            s.CreatedAt >= recentCutoff);

        if (isRapidDuplicate)
        {
            TempData["Error"] = "This transaction has already been processed.";
            return RedirectToInvestments();
        }

        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage ?? "Please verify the sell form fields.";
            return RedirectToInvestments();
        }

        // Server-side financial calculations:
        // Average Purchase Price = Remaining Purchase Cost / Remaining Quantity
        var avgPurchasePrice = availableShares > 0 ? (remainingCostBasis / availableShares) : (stock.BuyPrice ?? 0m);
        // Total Sale Amount = Selling Price * Quantity Sold
        var totalSaleAmount = Math.Round(model.SalePrice * model.QuantitySold, 2);
        // Cost Basis Sold = Average Purchase Price * Quantity Sold
        decimal costBasisSold;
        if (model.QuantitySold == availableShares)
        {
            costBasisSold = remainingCostBasis;
        }
        else
        {
            costBasisSold = Math.Round(avgPurchasePrice * model.QuantitySold, 2);
            if (costBasisSold > remainingCostBasis) costBasisSold = remainingCostBasis;
        }

        // Realised Profit/Loss = Total Sale Amount - Cost Basis Sold
        var realisedProfitLoss = totalSaleAmount - costBasisSold;
        // Remaining Quantity = Previous Quantity - Quantity Sold
        var newRemainingQuantity = availableShares - model.QuantitySold;
        // Remaining Purchase Cost = Previous Purchase Cost - Cost Basis Sold
        var newRemainingCost = Math.Max(0m, remainingCostBasis - costBasisSold);

        var investmentCategory = await GetOrCreateInvestmentCategoryAsync();

        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            var cleanSymbol = stock.Symbol ?? model.Symbol;
            var desc = string.IsNullOrEmpty(cleanSymbol)
                ? $"Stock Sale Proceeds: {stock.StockName}"
                : $"Stock Sale Proceeds: {stock.StockName} ({cleanSymbol})";

            // 1. Credit full sale amount to receiving account (Type = "Income")
            var proceedsTx = new Transaction
            {
                UserId = userId,
                CashAccountId = account!.Id,
                CategoryId = investmentCategory.Id,
                Type = "Income",
                Amount = totalSaleAmount,
                Description = desc,
                Remarks = $"Sold {model.QuantitySold} shares of {stock.StockName} at ₹{model.SalePrice:N2}/share. Sale proceeds: ₹{totalSaleAmount:N2}, Cost basis: ₹{costBasisSold:N2}, Realised P/L: {(realisedProfitLoss >= 0 ? "+" : "")}₹{realisedProfitLoss:N2}. Credited to {account.Name}. {model.Notes?.Trim()}",
                TransactionDate = model.SaleDate
            };
            _db.Transactions.Add(proceedsTx);
            await _db.SaveChangesAsync();

            // 2. Record StockSale history entry
            var sale = new StockSale
            {
                UserId = userId,
                StockInvestmentId = stock.Id,
                StockName = stock.StockName,
                Symbol = cleanSymbol,
                QuantitySold = model.QuantitySold,
                SalePrice = model.SalePrice,
                SaleProceeds = totalSaleAmount,
                CostBasis = costBasisSold,
                RealisedGainLoss = realisedProfitLoss,
                SaleDate = model.SaleDate,
                CashAccountId = account.Id,
                TransactionId = proceedsTx.Id,
                ClientRequestId = model.ClientRequestId?.Trim(),
                Notes = model.Notes?.Trim(),
                CreatedAt = DateTime.UtcNow
            };
            _db.StockSales.Add(sale);

            // 3. Update stock holding: reduce quantity and cost basis
            stock.Quantity = newRemainingQuantity;
            stock.RemainingAmount = newRemainingCost;
            if (newRemainingQuantity == 0)
            {
                stock.Status = StockHoldingStatuses.FullySold;
                stock.CurrentEstimatedValue = 0m;
            }
            else
            {
                stock.Status = StockHoldingStatuses.PartiallySold;
                stock.BuyPrice = Math.Round(newRemainingCost / newRemainingQuantity, 4);
                if (stock.CurrentEstimatedValue.HasValue && remainingCostBasis > 0)
                {
                    stock.CurrentEstimatedValue = Math.Round(stock.CurrentEstimatedValue.Value * ((decimal)newRemainingQuantity / availableShares), 2);
                }
            }
            stock.UpdatedAt = DateTime.UtcNow;

            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            var plFormatted = realisedProfitLoss >= 0
                ? $"+₹{realisedProfitLoss:N2} profit"
                : $"-₹{Math.Abs(realisedProfitLoss):N2} loss";

            TempData["Success"] = $"Sold {model.QuantitySold} shares of '{stock.StockName}' for ₹{totalSaleAmount:N2} ({plFormatted}). Credited to '{account.Name}'.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to sell stock {StockId} for user {UserId}", stock.Id, userId);
            TempData["Error"] = "Failed to record stock sale.";
        }

        return RedirectToInvestments();
    }

    // POST: /Investments/UpdateStockValuation
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateStockValuation(UpdateStockValuationViewModel model)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();

        var userId = currentUserId.Value;
        var stock = await _db.StockInvestments
            .SingleOrDefaultAsync(s => s.Id == model.StockId && s.UserId == userId);

        if (stock is null) return NotFound();

        if (model.EstimatedValue < 0)
        {
            TempData["Error"] = "Estimated valuation cannot be negative.";
            return RedirectToInvestments();
        }

        stock.CurrentEstimatedValue = model.EstimatedValue;
        stock.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Current valuation for '{stock.StockName}' updated to ₹{model.EstimatedValue:N2}.";
        return RedirectToInvestments();
    }

    // POST: /Investments/EditStock
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> EditStock(EditStockInvestmentViewModel model)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();

        var userId = currentUserId.Value;

        if (string.IsNullOrWhiteSpace(model.StockName))
            ModelState.AddModelError(nameof(model.StockName), "Stock name is required.");

        if (model.InvestmentAmount <= 0)
            ModelState.AddModelError(nameof(model.InvestmentAmount), "Investment amount must be greater than ₹0.00.");

        if (model.CurrentEstimatedValue.HasValue && model.CurrentEstimatedValue.Value < 0)
            ModelState.AddModelError(nameof(model.CurrentEstimatedValue), "Estimated valuation cannot be negative.");

        var account = await _db.CashAccounts
            .SingleOrDefaultAsync(a => a.Id == model.CashAccountId && a.UserId == userId && a.IsActive);
        if (account is null)
            ModelState.AddModelError(nameof(model.CashAccountId), "Please select a valid cash/bank account.");

        var stock = await _db.StockInvestments
            .Include(s => s.CashAccount)
            .SingleOrDefaultAsync(s => s.Id == model.Id && s.UserId == userId);

        if (stock is null) return NotFound();

        if (account is not null)
        {
            var currentBalance = await GetAvailableBalanceAsync(userId, account.Id, account.OpeningBalance);
            var effectiveAvailable = (model.CashAccountId == stock.CashAccountId)
                ? currentBalance + stock.InvestmentAmount
                : currentBalance;

            if (effectiveAvailable < model.InvestmentAmount)
            {
                ModelState.AddModelError(nameof(model.InvestmentAmount),
                    $"Insufficient funds in '{account.Name}'. Available cash: ₹{effectiveAvailable:N2}, required: ₹{model.InvestmentAmount:N2}.");
            }
        }

        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage ?? "Please verify the stock form fields.";
            return RedirectToInvestments();
        }

        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            var cleanSymbol = string.IsNullOrWhiteSpace(model.Symbol) ? null : model.Symbol.Trim().ToUpperInvariant();
            var desc = string.IsNullOrEmpty(cleanSymbol)
                ? $"Stock Investment: {model.StockName.Trim()}"
                : $"Stock Investment: {model.StockName.Trim()} ({cleanSymbol})";

            if (stock.FundingTransactionId.HasValue)
            {
                var tx = await _db.Transactions.FindAsync(stock.FundingTransactionId.Value);
                if (tx is not null)
                {
                    tx.CashAccountId = model.CashAccountId;
                    tx.Amount = model.InvestmentAmount;
                    tx.TransactionDate = model.InvestmentDate;
                    tx.Description = desc;
                    tx.Remarks = $"Purchased {model.StockName.Trim()} shares for ₹{model.InvestmentAmount:N2} (Modified). {model.Notes?.Trim()}";
                }
            }

            var diff = model.InvestmentAmount - stock.InvestmentAmount;
            stock.StockName = model.StockName.Trim();
            stock.Symbol = cleanSymbol;
            stock.Quantity = model.Quantity;
            stock.BuyPrice = model.BuyPrice;
            stock.InvestmentAmount = model.InvestmentAmount;
            stock.RemainingAmount = Math.Max(0m, (stock.RemainingAmount ?? stock.InvestmentAmount) + diff);
            stock.InvestmentDate = model.InvestmentDate;
            stock.CashAccountId = model.CashAccountId;
            if (model.CurrentEstimatedValue.HasValue)
            {
                stock.CurrentEstimatedValue = model.CurrentEstimatedValue.Value;
            }
            stock.Notes = model.Notes?.Trim();
            stock.UpdatedAt = DateTime.UtcNow;

            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"Stock investment '{stock.StockName}' updated successfully!";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to update Stock {StockId} for user {UserId}", model.Id, userId);
            TempData["Error"] = "Failed to update stock investment due to a server error.";
        }

        return RedirectToInvestments();
    }

    // POST: /Investments/DeleteStock
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteStock(int id)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue) return Forbid();

        var userId = currentUserId.Value;
        var stock = await _db.StockInvestments
            .Include(s => s.CashAccount)
            .SingleOrDefaultAsync(s => s.Id == id && s.UserId == userId);

        if (stock is null) return NotFound();

        await using var dbTx = await _db.Database.BeginTransactionAsync();
        try
        {
            // Remove linked stock sales and their transactions
            var sales = await _db.StockSales.Where(s => s.StockInvestmentId == id).ToListAsync();
            foreach (var sale in sales)
            {
                if (sale.TransactionId.HasValue)
                {
                    var sTx = await _db.Transactions.FindAsync(sale.TransactionId.Value);
                    if (sTx is not null) _db.Transactions.Remove(sTx);
                }
            }
            if (sales.Count > 0)
            {
                _db.StockSales.RemoveRange(sales);
            }

            // Remove linked stock purchases and their transactions
            var purchases = await _db.StockPurchases.Where(p => p.StockInvestmentId == id).ToListAsync();
            foreach (var purchase in purchases)
            {
                if (purchase.TransactionId.HasValue)
                {
                    var pTx = await _db.Transactions.FindAsync(purchase.TransactionId.Value);
                    if (pTx is not null) _db.Transactions.Remove(pTx);
                }
            }
            if (purchases.Count > 0)
            {
                _db.StockPurchases.RemoveRange(purchases);
            }

            if (stock.FundingTransactionId.HasValue)
            {
                var tx = await _db.Transactions.FindAsync(stock.FundingTransactionId.Value);
                if (tx is not null) _db.Transactions.Remove(tx);
            }

            var alerts = await _db.Alerts
                .Where(a => a.UserId == userId && a.Title.Contains(stock.StockName))
                .ToListAsync();
            if (alerts.Count > 0) _db.Alerts.RemoveRange(alerts);

            var stockName = stock.StockName;
            var amount = stock.InvestmentAmount;
            var accName = stock.CashAccount?.Name ?? "Cash Account";

            _db.StockInvestments.Remove(stock);
            await _db.SaveChangesAsync();
            await dbTx.CommitAsync();

            TempData["Success"] = $"Stock investment '{stockName}' was deleted and ₹{amount:N2} was restored to '{accName}'.";
        }
        catch (Exception ex)
        {
            await dbTx.RollbackAsync();
            _logger.LogError(ex, "Failed to delete Stock {StockId} for user {UserId}", id, userId);
            TempData["Error"] = "Failed to delete stock investment.";
        }

        return RedirectToInvestments();
    }
}
