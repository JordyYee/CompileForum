namespace CompileForum.Web.Infrastructure;

/// <summary>業務操作的結果。失敗時 Error 是可以直接顯示給使用者的說明。</summary>
public class OperationResult
{
    protected OperationResult(string? error) => Error = error;

    public string? Error { get; }

    public bool Succeeded => Error is null;

    public static OperationResult Success() => new(null);

    public static OperationResult Failure(string error) => new(error);

    public static OperationResult<T> Success<T>(T value) => new(value, null);

    public static OperationResult<T> Failure<T>(string error) => new(default, error);
}

public sealed class OperationResult<T> : OperationResult
{
    private readonly T? _value;

    internal OperationResult(T? value, string? error)
        : base(error) => _value = value;

    public T Value => Succeeded ? _value! : throw new InvalidOperationException("操作失敗時沒有結果值。");
}
