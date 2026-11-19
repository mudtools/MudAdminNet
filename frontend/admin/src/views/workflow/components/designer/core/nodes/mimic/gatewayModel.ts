// @ts-nocheck 上游非严格模式 vendored 源码，类型不入本仓门禁；行为由契约单测锁定（见 UPSTREAM.md）
import { RectNodeModel } from '@logicflow/core'
import {setCommonStyle} from "../../tool";
export class GatewayModel extends RectNodeModel {

  initNodeData(data) {
    super.initNodeData(data);
    this.width = 70;
    this.height = 30;
    this.radius = 5;
  }
  getNodeStyle() {
    return setCommonStyle(super.getNodeStyle(), this.properties, "node", "mimic");
  }

  getTextStyle() {
    const style = super.getTextStyle();
    style.display = 'none';
    return style;
  }
}

