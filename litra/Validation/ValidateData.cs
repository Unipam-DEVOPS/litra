namespace litra.Validation;

public static class ValidateData
{
    public static string ValidateRequiredText(
        string value,
        string paramName,
        string message)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException(message, paramName);
        }
        return value.Trim();
    }

    public static decimal ValidatePositiveNumber(
        decimal value,
        string paramName,
        string message)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: paramName,
                message: message
                );
        }
        return value;
    }

    public static int ValidatePositiveNumber(
        int value,
        string paramName,
        string message)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                paramName: paramName,
                message: message
            );
        }
        return value;
    }
    
}