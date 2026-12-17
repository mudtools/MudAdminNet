/** 表单 Schema 词表与限额：白名单从共享清单 workflow-form-controls.json 派生，禁止手写第二份。 */

import controlsManifest from '../workflow-form-controls.json';

export const SCHEMA_VERSION = 1;
export const ENGINE = 'form-create';
/** 与后端、设计器一致的引擎版本口径。 */
export const DEFAULT_ENGINE_VERSION = '3.3.6';
export const MAX_BYTES = 256 * 1024;
export const MAX_DEPTH = 20;
export const MAX_NODES = 500;

interface ControlsSection {
  designerHidden?: boolean;
  menu: string;
  open: boolean;
  types: string[];
}

interface ManifestShape {
  allowedKeys: string[];
  billCode: { keys: string[] };
  control: { conditions: string[]; keys: string[]; methods: string[] };
  controls: ControlsSection[];
  forbiddenKeys: string[];
  validate: {
    keys: string[];
    modes: string[];
    triggers: string[];
    types: string[];
  };
}

const manifest = controlsManifest as ManifestShape;

/** 允许的控件/布局类型（与后端 AllowedTypes 一致）。 */
export const ALLOWED_TYPES: readonly string[] = [
  ...new Set(
    manifest.controls
      .filter((control) => control.open)
      .flatMap((control) => control.types),
  ),
];

/** 设计器面板裁剪：闭合项隐藏；designerHidden 项保存放行但内置面板项隐藏。 */
export const HIDDEN_DESIGNER_ITEMS: string[] = manifest.controls
  .filter((control) => !control.open || control.designerHidden === true)
  .map((control) => control.menu);

/** 声明式联动词表（rule.control）。 */
export const CONTROL_KEYS: readonly string[] = manifest.control.keys;
export const CONTROL_METHODS: readonly string[] = manifest.control.methods;
export const CONTROL_CONDITIONS: readonly string[] =
  manifest.control.conditions;

/** 字段校验词表（rule.validate）。 */
export const VALIDATE_KEYS: readonly string[] = manifest.validate.keys;
export const VALIDATE_MODES: readonly string[] = manifest.validate.modes;
export const VALIDATE_TYPES: readonly string[] = manifest.validate.types;
export const VALIDATE_TRIGGERS: readonly string[] = manifest.validate.triggers;

/** 单据编号控件属性白名单。 */
export const BILL_CODE_PROP_KEYS: readonly string[] = manifest.billCode.keys;

/** rule 节点允许出现的键。 */
export const ALLOWED_KEYS: readonly string[] = manifest.allowedKeys;

/** 危险键：脚本/注入类键一律拒绝（比较时忽略大小写）。 */
export const FORBIDDEN_KEYS: readonly string[] = manifest.forbiddenKeys;

export const FIELD_PATTERN = /^[A-Za-z_]\w{0,63}$/;
export const REMOTE_SOURCE_KEY_PATTERN = /^[A-Za-z][A-Za-z0-9_-]{0,63}$/;
/** 单据编号规则编码格式（与系统域编码规则校验一致）。 */
export const BILL_RULE_CODE_PATTERN = /^[A-Za-z][A-Za-z0-9_]{2,63}$/;
/** 正则长度上限与后端一致。 */
export const MAX_PATTERN_LENGTH = 512;

/** 子表单/分组：子规则存放在 props.rule（form-create 运行时组件契约）。 */
export const SUBFORM_TYPES: ReadonlySet<string> = new Set(['group', 'subForm']);

/** 不支持公式计算的目标类型（与后端 NonCalculableTypes 一致）。 */
export const NON_CALCULABLE_TYPES: ReadonlySet<string> = new Set([
  'aAlert',
  'aDivider',
  'checkbox',
  'col',
  'div',
  'fcRow',
  'fcTitle',
  'group',
  'slider',
  'subForm',
  'upload',
]);
