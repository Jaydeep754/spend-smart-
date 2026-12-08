using SpendSmart.Models;
using SpendSmart.Services;

namespace SpendSmart.Tests;

public sealed class QuickEntryParserTests
{
    private static readonly DateTime Today = new(2026, 12, 5);

    private static readonly Category[] Categories =
    {
        new() { Id = 1, Name = "Food and dining", Type = TransactionTypes.Expense, IsActive = true },
        new() { Id = 2, Name = "Transportation", Type = TransactionTypes.Expense, IsActive = true },
        new() { Id = 3, Name = "Shopping", Type = TransactionTypes.Expense, IsActive = true },
        new() { Id = 4, Name = "Pocket Money", Type = TransactionTypes.Income, IsActive = true },
        new() { Id = 5, Name = "Salary", Type = TransactionTypes.Income, IsActive = true },
    };

    private static readonly CashAccount[] Accounts =
    {
        new() { Id = 10, Name = "HDFC Bank", IsActive = true },
        new() { Id = 11, Name = "Cash Wallet", IsActive = true },
    };

    private static QuickEntryResult Parse(string text) =>
        QuickEntryParser.Parse(text, Categories, Accounts, defaultAccountId: 10, Today);

    [Fact]
    public void Amount_category_and_title()
    {
        var r = Parse("250 food lunch");

        Assert.True(r.IsValid);
        Assert.Equal(250m, r.Amount);
        Assert.Equal(TransactionTypes.Expense, r.Type);
        Assert.Equal("Food and dining", r.CategoryName);
        Assert.Equal("Lunch", r.Title);
        Assert.Equal(10, r.AccountId);
        Assert.Equal(Today, r.Date);
    }

    [Fact]
    public void Plus_sign_means_income()
    {
        var r = Parse("+3000 pocket money");

        Assert.Equal(3000m, r.Amount);
        Assert.Equal(TransactionTypes.Income, r.Type);
        Assert.Equal("Pocket Money", r.CategoryName);
    }

    [Fact]
    public void At_account_and_relative_date()
    {
        var r = Parse("120 auto @cash yesterday");

        Assert.Equal(120m, r.Amount);
        Assert.Equal("Transportation", r.CategoryName);
        Assert.Equal(11, r.AccountId);
        Assert.Equal(Today.AddDays(-1), r.Date);
    }

    [Fact]
    public void K_suffix_multiplies_by_a_thousand()
    {
        Assert.Equal(1500m, Parse("1.5k shopping").Amount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Empty_text_is_invalid(string? text)
    {
        var r = QuickEntryParser.Parse(text, Categories, Accounts, 10, Today);

        Assert.False(r.IsValid);
        Assert.NotEmpty(r.Errors);
    }

    [Fact]
    public void Text_without_amount_is_invalid()
    {
        Assert.False(Parse("food lunch").IsValid);
    }
}
