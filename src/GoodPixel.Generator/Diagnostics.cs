namespace GoodPixel.Generator;

/// <summary>Documented, stable process exit codes shared by every command on every OS.</summary>
public static class ExitCodes
{
    public const int Success = 0;
    public const int Unexpected = 1;
    public const int InvalidOptions = 2;
    public const int ValidationFailed = 3;
    public const int IoFailure = 4;
    public const int Conflict = 5;
    public const int ExternalFailure = 6;
    public const int Cancelled = 130;

    public static int For(ErrorKind kind) => kind switch
    {
        ErrorKind.InvalidOptions => InvalidOptions,
        ErrorKind.Validation => ValidationFailed,
        ErrorKind.Io => IoFailure,
        ErrorKind.Conflict => Conflict,
        ErrorKind.External => ExternalFailure,
        ErrorKind.Cancelled => Cancelled,
        _ => Unexpected,
    };
}

/// <summary>Failure category; maps one-to-one to an exit code.</summary>
public enum ErrorKind
{
    Unexpected,
    InvalidOptions,
    Validation,
    Io,
    Conflict,
    External,
    Cancelled,
}

/// <summary>A machine-readable warning or error. <see cref="Code"/> values are stable and documented.</summary>
public sealed record Diagnostic
{
    public required string Code { get; init; }

    public required string Message { get; init; }

    public string? Path { get; init; }

    public string? Field { get; init; }

    public string? Remediation { get; init; }

    public static Diagnostic Warn(string code, string message, string? path = null, string? field = null) =>
        new() { Code = code, Message = message, Path = path, Field = field };
}

/// <summary>An expected, reportable failure (bad options, invalid file, conflict, IO, Git).</summary>
public sealed class GeneratorException : Exception
{
    public GeneratorException()
        : this(ErrorKind.Unexpected, "internal", "Unexpected failure.")
    {
    }

    public GeneratorException(string message)
        : this(ErrorKind.Unexpected, "internal", message)
    {
    }

    public GeneratorException(string message, Exception innerException)
        : base(message, innerException)
    {
        Kind = ErrorKind.Unexpected;
        Code = "internal";
    }

    public GeneratorException(
        ErrorKind kind,
        string code,
        string message,
        string? path = null,
        string? field = null,
        string? remediation = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
        Code = code;
        DiagnosticPath = path;
        Field = field;
        Remediation = remediation;
    }

    public ErrorKind Kind { get; }

    public string Code { get; }

    public string? DiagnosticPath { get; }

    public string? Field { get; }

    public string? Remediation { get; }

    public Diagnostic ToDiagnostic() => new()
    {
        Code = Code,
        Message = Message,
        Path = DiagnosticPath,
        Field = Field,
        Remediation = Remediation,
    };

    public static GeneratorException Options(string code, string message, string? field = null, string? remediation = null) =>
        new(ErrorKind.InvalidOptions, code, message, field: field, remediation: remediation);
}
