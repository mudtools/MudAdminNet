/**
 * 跨端共享的基础类型。
 *
 * 后端 long 主键统一按字符串下发（超过 JS 安全整数会丢精度），
 * 因此 ID 同时兼容 number 与 string，三端（admin / home / app）与共享包
 * 都从这里引用，禁止各自重复声明。
 */

/** 通用主键类型 */
export type ID = number | string;

/** 主键数组（批量删除 / 批量查询） */
export type IDS = (number | string)[];

/** 审计字段（后端 BaseEntity 投影） */
export interface BaseEntity {
  createBy?: string;
  createDept?: string;
  createTime?: string;
  updateBy?: string;
  updateTime?: string;
}
