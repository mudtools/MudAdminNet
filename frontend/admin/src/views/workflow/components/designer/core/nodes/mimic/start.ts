// @ts-nocheck 上游非严格模式 vendored 源码，类型不入本仓门禁；行为由契约单测锁定（见 UPSTREAM.md）
import {BaseNodeModel} from "./baseNodeModel";
import {BaseNodeView} from "./baseNodeView";

class StartModel extends BaseNodeModel {}

class StartView extends BaseNodeView {}

export default {
  type: "start",
  model: StartModel,
  view: StartView,
};

