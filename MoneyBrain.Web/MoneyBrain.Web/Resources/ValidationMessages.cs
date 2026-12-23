using System.Resources;

namespace MoneyBrain.Web.Resources;

/// <summary>Culture-sensitive properties for DataAnnotations and query validation.</summary>
internal static class ValidationMessages
{
    private static readonly ResourceManager Resources = new(typeof(SharedResource));

    public static string Required => Get("Msg_Required");
    public static string InvalidEmail => Get("Msg_InvalidEmail");
    public static string Phone => Get("Validation_Phone");
    public static string PasswordMismatch => Get("Validation_PasswordMismatch");
    public static string PasswordLength => Get("Validation_PasswordLength");
    public static string CodeLength => Get("Validation_CodeLength");
    public static string NameLength => Get("Validation_NameLength");
    public static string FilterProperty => Get("Insight_FilterRequired");
    public static string AggregationProperty => Get("Insight_AggregationRequired");
    public static string ChartXAxis => Get("Insight_XAxisRequired");
    public static string ChartYAxis => Get("Insight_YAxisRequired");
    public static string DateRequired => Get("Import_DateRequired");
    public static string AmountRequired => Get("Import_AmountRequired");
    public static string InvalidAccount => Get("Import_InvalidAccount");
    public static string MissingFields => Get("Import_MissingFields");

    public static string InvalidDate(string format, string value) =>
        string.Format(Get("Import_InvalidDate"), format, value);

    public static string InvalidAmount(string format, string value) =>
        string.Format(Get("Import_InvalidAmount"), format, value);

    public static string RowError(int row, string error) =>
        string.Format(Get("Import_RowError"), row, error);

    private static string Get(string key) =>
        Resources.GetString(key) ?? throw new MissingManifestResourceException(key);
}
