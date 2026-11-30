namespace PricePulse.Core.Exceptions;

public class MarketplaceScrapingException : Exception
{
    public MarketplaceScrapingException(string message) : base(message) { }
    public MarketplaceScrapingException(string message, Exception innerException) : base(message, innerException) { }
}

public class MarketplaceUnavailableException : MarketplaceScrapingException
{
    public int? StatusCode { get; }

    public MarketplaceUnavailableException(string message, int? statusCode = null) 
        : base(message)
    {
        StatusCode = statusCode;
    }

    public MarketplaceUnavailableException(string message, Exception innerException, int? statusCode = null) 
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }
}

public class ProductNotFoundException : MarketplaceScrapingException
{
    public string? Sku { get; }

    public ProductNotFoundException(string message, string? sku = null) 
        : base(message)
    {
        Sku = sku;
    }

    public ProductNotFoundException(string message, Exception innerException, string? sku = null) 
        : base(message, innerException)
    {
        Sku = sku;
    }
}
