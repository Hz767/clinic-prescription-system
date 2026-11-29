using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;

namespace Clinic.Api.Middleware;

/// <summary>
/// 全局异常兜底（IExceptionHandler 实现）：把内核抛出的中文业务异常统一映射为
/// HTTP 状态码与 { message } 响应体，避免未捕获异常变成不可读的空 500。
/// Controller 内已有的 try/catch 仍然优先生效，本处理器负责兜住遗漏的端点。
/// </summary>
public sealed class ApiExceptionHandler : IExceptionHandler
{
    private readonly ILogger<ApiExceptionHandler> _logger;

    public ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) => _logger = logger;

    public async ValueTask<bool> TryHandleAsync(
        HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        // 客户端主动断开：无需写响应，避免二次异常
        if (context.RequestAborted.IsCancellationRequested)
            return true;

        // 响应已开始写出时无法再改状态码，交由服务器记录并中断连接
        if (context.Response.HasStarted)
        {
            _logger.LogError(exception, "响应已开始，无法回写异常。路径 {Path}", context.Request.Path);
            return false;
        }

        var (statusCode, payload) = Map(exception);

        if (statusCode >= StatusCodes.Status500InternalServerError)
            _logger.LogError(exception, "未处理异常：{Method} {Path}", context.Request.Method, context.Request.Path);
        else
            _logger.LogInformation(exception, "业务异常 {Status}：{Method} {Path}", statusCode,
                context.Request.Method, context.Request.Path);

        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        await context.Response.WriteAsJsonAsync(payload, cancellationToken);
        return true;
    }

    private static (int StatusCode, object Payload) Map(Exception ex) => ex switch
    {
        ValidationException ve => (StatusCodes.Status400BadRequest, new
        {
            Message = "请求参数校验失败",
            Errors = ve.Errors.Select(e => new { e.PropertyName, e.ErrorMessage })
        }),
        UnauthorizedAccessException ue => (StatusCodes.Status401Unauthorized, new { Message = ue.Message }),
        ArgumentException ae => (StatusCodes.Status400BadRequest, new { Message = ae.Message }),
        KeyNotFoundException knf => (StatusCodes.Status404NotFound, new { Message = knf.Message }),
        InvalidOperationException ioe => (StatusCodes.Status409Conflict, new { Message = ioe.Message }),
        _ => (StatusCodes.Status500InternalServerError, new { Message = "服务器内部错误，请稍后重试" })
    };
}
