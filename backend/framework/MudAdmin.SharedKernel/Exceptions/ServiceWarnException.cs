namespace MudAdmin.SharedKernel.Exceptions;

/// <summary>
/// 业务警告（对应源 R.warn → code 601）：操作被业务规则拒绝但不算错误，
/// 前端按"警告"提示而非错误弹窗（如"默认部门,不允许删除"）。
/// </summary>
public class ServiceWarnException : ServiceException
{
    public ServiceWarnException(string message) : base(Domain.HttpStatus.Warn, message)
    {
    }
}
