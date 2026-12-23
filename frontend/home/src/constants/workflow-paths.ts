/**
 * 业务端工作流相关路由的唯一真相源。
 *
 * 这些路径由后端种子菜单生成（`TaskDir` 下的 `/task/*`），因此不在静态路由表里，
 * 但前端多处需要跳转；集中在此，后端调整菜单 path 时只需改一处。
 */
export const BIZ_TASK_PATHS = {
  /** 发起中心 */
  start: '/task/start',
  /** 我的待办 */
  waiting: '/task/taskWaiting',
  /** 我的已办 */
  finished: '/task/taskFinish',
  /** 我的抄送 */
  copy: '/task/taskCopyList',
  /** 我发起的 */
  started: '/task/myDocument',
} as const;

/** 按种子菜单顺序的「我的待办 / 我的已办 / 我的抄送 / 我发起的」映射 */
export const BIZ_TASK_LIST_PATHS = {
  copy: BIZ_TASK_PATHS.copy,
  finished: BIZ_TASK_PATHS.finished,
  started: BIZ_TASK_PATHS.started,
  waiting: BIZ_TASK_PATHS.waiting,
} as const;
/** 在线表单发起页（独立整页表单，非抽屉）。 */
export const BIZ_FORM_START_PATH = '/workflow/form/start';
