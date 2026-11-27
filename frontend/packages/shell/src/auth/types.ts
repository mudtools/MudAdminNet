export interface AuthFormShellProps {
  /** 错误提示 */
  error?: string;
  /** 信息提示（error 优先） */
  info?: string;
  /** 是否处于加载中（入口配置等） */
  loading?: boolean;
}
