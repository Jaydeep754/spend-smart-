using System.Globalization;
using System.Text.RegularExpressions;
using SpendSmart.Models;

namespace SpendSmart.Services;

/// <summary>Result of parsing one quick-add line such as "250 food lunch @bob yesterday".</summary>
public sealed class QuickEntryResult
{
    public decimal? Amount { get; set; }
    public string Type { get; set; } = TransactionTypes.Expense;
    public string? CategoryName { get; set; }
    /// <summary>True when no word matched a category and a catch-all category was used.</summary>
    public bool CategoryGuessed { get; set; }
    public int? AccountId { get; set; }
    public string? AccountName { get; set; }
    public DateTime Date { get; set; }
    public string Title { get; set; } = "";
    public List<string> Errors { get; } = [];
    public bool IsValid => Errors.Count == 0 && Amount is > 0 && CategoryName is not null && AccountId is not null;
}

/// <summary>
/// Parses a free-text line into a transaction. Pure function (no database access) so it is easy to test.
///
/// Syntax (any order, only the amount is required):
///   250            amount (also 1.5k, ₹250, rs250). A leading "+" means income.
///   food / uber    category, matched by name or by common words (see <see cref="Synonyms"/>)
///   #shopping      force a category by name
///   @cash / @bob   account, matched against account names
///   yesterday, today, mon..sun, 3/12, 3-12-2026   date
///   income / received / got   mark as income
///   everything else becomes the title
/// </summary>
public static class QuickEntryParser
{
    private static readonly Regex AmountRegex =
        new(@"^(?<sign>[+-])?(?:₹|rs\.?|inr)?(?<num>\d+(?:\.\d{1,2})?)(?<k>k)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DateRegex =
        new(@"^(?<d>\d{1,2})[/\-.](?<m>\d{1,2})(?:[/\-.](?<y>\d{2}|\d{4}))?$", RegexOptions.Compiled);

    private static readonly HashSet<string> IncomeWords = new(StringComparer.OrdinalIgnoreCase)
        { "income", "received", "receive", "got", "earned", "credit", "credited" };

    // Filler words dropped from the title ("spent 200 on food" -> title "food").
    private static readonly HashSet<string> FillerWords = new(StringComparer.OrdinalIgnoreCase)
        { "on", "for", "at", "to", "from", "spent", "paid", "pay", "bought", "the", "a", "an", "rs", "inr", "₹" };

    /// <summary>Everyday words -> category name. Only names that exist as active categories are used.</summary>
    private static readonly Dictionary<string, string> Synonyms = BuildSynonyms(new()
    {
        ["Food and dining"] = "food lunch dinner breakfast snack snacks chai tea coffee zomato swiggy restaurant hotel grocery groceries pizza burger meal canteen mess juice biryani maggi dominos kfc mcdonalds cafe dine dining eat",
        ["Transportation"] = "transport auto uber ola rapido bus metro train cab taxi petrol fuel diesel travel flight parking toll rickshaw bike",
        ["Shopping"] = "shopping shop clothes clothing amazon flipkart myntra meesho shoes dress shirt jeans",
        ["Health and wellness"] = "health medicine medicines doctor gym pharmacy hospital clinic medical chemist",
        ["Education"] = "education book books course fees fee college school tuition exam stationery notebook pen udemy",
        ["Bills and subscriptions"] = "bill bills recharge mobile wifi internet electricity netflix spotify prime hotstar subscription jio airtel",
        ["Home and living"] = "rent home furniture kitchen household maid laundry",
        ["Entertainment"] = "entertainment movie movies cinema game games gaming party concert outing",
        ["Gifts"] = "gifts present",
        ["Finance and debt"] = "loan emi debt interest insurance tax",
        ["Salary"] = "salary stipend wage wages",
        ["Pocket Money"] = "pocket pocketmoney allowance",
        ["Business"] = "business freelance freelancing client sale",
        ["Investments"] = "dividend returns",
    });

    private static Dictionary<string, string> BuildSynonyms(Dictionary<string, string> map)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (category, words) in map)
            foreach (var word in words.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                result.TryAdd(word, category);
        return result;
    }

    public static QuickEntryResult Parse(
        string? text,
        IReadOnlyList<Category> categories,
        IReadOnlyList<CashAccount> accounts,
        int? defaultAccountId,
        DateTime today)
    {
        var result = new QuickEntryResult { Date = today.Date };
        var tokens = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (tokens.Count == 0)
        {
            result.Errors.Add("Type an amount, e.g. \"250 food lunch\".");
            return result;
        }

        var titleWords = new List<string>();
        Category? category = null;
        var explicitIncome = false;
        string? accountQuery = null;

        foreach (var raw in tokens)
        {
            var token = raw.Trim(',', ';');
            if (token.Length == 0) continue;

            // Amount (first one wins)
            var amountMatch = AmountRegex.Match(token);
            if (result.Amount is null && amountMatch.Success)
            {
                var value = decimal.Parse(amountMatch.Groups["num"].Value, CultureInfo.InvariantCulture);
                if (amountMatch.Groups["k"].Success) value *= 1000m;
                result.Amount = value;
                if (amountMatch.Groups["sign"].Value == "+") explicitIncome = true;
                continue;
            }

            // Account: @name
            if (token.StartsWith('@') && token.Length > 1)
            {
                accountQuery = token[1..];
                continue;
            }

            // Explicit category: #name
            if (token.StartsWith('#') && token.Length > 1)
            {
                category = FindCategoryByName(token[1..], categories, preferType: null) ?? category;
                continue;
            }

            if (IncomeWords.Contains(token)) { explicitIncome = true; continue; }

            if (TryParseDate(token, today, out var date)) { result.Date = date; continue; }

            // Category from a known word (keep the word in the title: "lunch" is a good title)
            category ??= FindCategoryForWord(token, categories);

            if (!FillerWords.Contains(token)) titleWords.Add(token);
        }

        if (result.Amount is null or <= 0)
            result.Errors.Add("Start with an amount, e.g. \"250 food lunch\".");
        else if (result.Amount > 999_999_999m)
            result.Errors.Add("That amount is too large.");

        // Type: "+" / income words win; otherwise follow the matched category's type.
        result.Type = explicitIncome || category?.Type == TransactionTypes.Income
            ? TransactionTypes.Income
            : TransactionTypes.Expense;

        // Category must match the type; otherwise fall back to a catch-all of that type.
        if (category is null || category.Type != result.Type)
        {
            category = FindCategoryByName(result.Type == TransactionTypes.Income ? "Other" : "Miscellaneous", categories, result.Type)
                       ?? FindCategoryByName("Others", categories, result.Type)
                       ?? categories.FirstOrDefault(c => c.Type == result.Type);
            result.CategoryGuessed = true;
        }
        result.CategoryName = category?.Name;
        if (category is null) result.Errors.Add($"No active {result.Type.ToLowerInvariant()} category exists.");

        // Account: @query, else the last-used account, else the first one.
        CashAccount? account = null;
        if (accountQuery is not null)
        {
            account = FindAccount(accountQuery, accounts);
            if (account is null) result.Errors.Add($"No account matches \"@{accountQuery}\".");
        }
        account ??= accountQuery is null
            ? accounts.FirstOrDefault(a => a.Id == defaultAccountId) ?? accounts.FirstOrDefault()
            : null;
        if (account is null && accountQuery is null) result.Errors.Add("Add a wallet or bank account first.");
        result.AccountId = account?.Id;
        result.AccountName = account?.Name;

        // "250 food lunch" -> title "Lunch": drop words that just repeat the category name,
        // as long as something else is left for the title.
        if (category is not null)
        {
            var nameWords = category.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var specific = titleWords.Where(w => !(w.Length >= 3 &&
                nameWords.Any(n => n.StartsWith(w, StringComparison.OrdinalIgnoreCase)))).ToList();
            if (specific.Count > 0) titleWords = specific;
        }

        var title = string.Join(' ', titleWords);
        if (title.Length > 200) title = title[..200];
        result.Title = title.Length == 0
            ? category?.Name ?? ""
            : char.ToUpper(title[0], CultureInfo.InvariantCulture) + title[1..];

        return result;
    }

    private static Category? FindCategoryForWord(string word, IReadOnlyList<Category> categories)
    {
        if (Synonyms.TryGetValue(word, out var name) && FindCategoryByName(name, categories, null) is { } bySynonym)
            return bySynonym;
        if (word.Length < 4) return null;
        // "transport" -> Transportation, "health" -> Health and wellness
        return categories.FirstOrDefault(c => c.Type != "Transfer" &&
            c.Name.Split(' ').Any(w => w.StartsWith(word, StringComparison.OrdinalIgnoreCase)));
    }

    private static Category? FindCategoryByName(string name, IReadOnlyList<Category> categories, string? preferType)
    {
        var matches = categories.Where(c => c.Type != "Transfer" &&
            (c.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ||
             c.Name.Replace(" ", "").Equals(name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) ||
             c.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase))).ToList();
        return matches.FirstOrDefault(c => preferType is null || c.Type == preferType);
    }

    private static CashAccount? FindAccount(string query, IReadOnlyList<CashAccount> accounts)
    {
        var q = query.Replace("_", " ");
        return accounts.FirstOrDefault(a => a.Name.Equals(q, StringComparison.OrdinalIgnoreCase))
            ?? accounts.FirstOrDefault(a => a.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            ?? accounts.FirstOrDefault(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
            ?? (q.Equals("cash", StringComparison.OrdinalIgnoreCase)
                ? accounts.FirstOrDefault(a => a.AccountType == "Cash Wallet")
                : null);
    }

    private static bool TryParseDate(string token, DateTime today, out DateTime date)
    {
        date = today.Date;
        switch (token.ToLowerInvariant())
        {
            case "today": return true;
            case "yesterday": case "yday": date = today.Date.AddDays(-1); return true;
        }

        // Weekday name -> most recent such day (today counts)
        foreach (DayOfWeek dow in Enum.GetValues<DayOfWeek>())
        {
            var full = dow.ToString();
            if (token.Length >= 3 && full.StartsWith(token, StringComparison.OrdinalIgnoreCase))
            {
                var diff = ((int)today.DayOfWeek - (int)dow + 7) % 7;
                date = today.Date.AddDays(-diff);
                return true;
            }
        }

        // d/m, d-m-yyyy (Indian day-first order). Without a year: the most recent such date.
        var m = DateRegex.Match(token);
        if (!m.Success) return false;
        var day = int.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture);
        var month = int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture);
        var year = today.Year;
        if (m.Groups["y"].Success)
        {
            year = int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture);
            if (year < 100) year += 2000;
        }
        if (month is < 1 or > 12 || year is < 2000 or > 2100 || day < 1 || day > DateTime.DaysInMonth(year, month))
            return false;
        date = new DateTime(year, month, day);
        if (!m.Groups["y"].Success && date > today.Date) date = date.AddYears(-1);
        return true;
    }
}
