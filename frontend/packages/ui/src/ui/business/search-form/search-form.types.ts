/** 搜索字段类型 */
export type SearchFieldType =
  'dateRange' | 'input' | 'number' | 'select' | 'slot';

/**
 * 提交值字典：键为字段名；日期范围已转为 params.beginTime/endTime 对象。
 * 视图侧统一使用该类型，避免各处手写 `Record<string, any>`。
 */
export type SearchValues = Record<
  string,
  number | Record<string, unknown> | string | undefined
>;

/** 搜索区字段声明 */
export interface SearchField {
  /** 折叠时常驻展示 */
  alwaysVisible?: boolean;
  /** 是否可清空，默认 true */
  allowClear?: boolean;
  /** 默认值，重置时回到该值 */
  defaultValue?: any;
  /** 字典名，内部自动调用 getDictOptions */
  dict?: string;
  /** 字段名 */
  name: string;
  /** 标签 */
  label: string;
  /** 数字输入最小值 */
  min?: number;
  /** 外部选项（select 使用），优先级高于 dict */
  options?: { label: string; value: any }[];
  /** 占位文案，未设置时使用全局默认文案 */
  placeholder?: string;
  /** type=slot 时的插槽名，默认 `field-${name}` */
  slot?: string;
  /** 取值转换：dayRange 会删除原字段并写入 params */
  transform?: 'dayRange';
  /** 控件类型，默认 input */
  type?: SearchFieldType;
}

/** 通用关键词查询配置 */
export interface SearchKeywordConfig {
  /** 默认值，重置时回到该值 */
  defaultValue?: string;
  /** 标签，默认“关键词” */
  label?: string;
  /** 提交字段名，默认 keyword */
  name?: string;
  /** 占位文案，默认“请输入关键字查询” */
  placeholder?: string;
}

/** SearchForm 对外暴露的实例方法，与 VxeTableSearchFormInstance 兼容 */
export interface SearchFormInstance {
  getValues: () => Record<string, any>;
  resetFields: () => void;
  setValues: (values: Record<string, any>) => void;
  validate: () => Promise<any>;
}
