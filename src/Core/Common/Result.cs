namespace HelveticRolls.Core.Common;

/// <summary>稳定的错误码供程序判断，Path 可指向 Mod 文件、数据字段或指令参数。</summary>
public sealed record ValidationError(string Code, string Message, string? Path = null);

/// <summary>统一承载成功值或一条校验错误。读取失败结果的值会立即报错。</summary>
public sealed class Result<T>
{
    private readonly T? _value;
    public ValidationError? Error { get; }
    public bool IsSuccess => Error is null;
    public T Value => IsSuccess ? _value! : throw new InvalidOperationException(Error!.Message);

    private Result(T? value, ValidationError? error) => (_value, Error) = (value, error);

    public static Result<T> Success(T value) => new(value, null);

    public static Result<T> Failure(ValidationError error) =>
        new(default, error ?? throw new ArgumentNullException(nameof(error)));
}
