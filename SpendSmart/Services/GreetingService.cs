namespace SpendSmart.Services;

public interface IGreetingService
{
    string GetGreeting();
}

public sealed class GreetingService : IGreetingService
{
    public string GetGreeting()
    {
        var hour = DateTime.Now.Hour;
        return hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
    }
}
