// @ts-nocheck 上游非严格模式 vendored 源码，类型不入本仓门禁；行为由契约单测锁定（见 UPSTREAM.md）
import { CircleNode, CircleNodeModel } from "@logicflow/core";
import {setCommonStyle} from "../../tool";

class endModel extends CircleNodeModel {

  initNodeData(data) {
    super.initNodeData(data);
    this.r = 20
  }

  getNodeStyle() {
    const style = setCommonStyle(super.getNodeStyle(), this.properties, "node", "mimic");
    style.strokeWidth = 4;
    return style;
  }
}

class endView extends CircleNode {}

export default {
  type: "end",
  model: endModel,
  view: endView,
};
