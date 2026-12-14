namespace DecisionBoard.Api.Domain;

public class DomainException(string code, int status, string message, object? extra = null) : Exception(message)
{
    public string Code { get; } = code;

    public int Status { get; } = status;

    public object? Extra { get; } = extra;
}
