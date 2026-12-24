using System.Text.Json;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>智能体草稿配置的 Draft 2020-12 Schema；服务端校验仍是最终准绳。</summary>
public static class AiAgentConfigSchema
{
    private const string SchemaJson = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "title": "AiAgentDraftConfig",
          "type": "object",
          "additionalProperties": false,
          "required": ["mode", "modelKey", "prompt"],
          "properties": {
            "mode": { "type": "string", "enum": ["single", "hierarchical"] },
            "modelKey": {
              "type": "string",
              "minLength": 1,
              "maxLength": 50,
              "pattern": "^[a-z0-9][a-z0-9_-]*$"
            },
            "prompt": {
              "type": "object",
              "additionalProperties": false,
              "required": ["promptKey"],
              "properties": {
                "promptKey": {
                  "type": "string",
                  "minLength": 1,
                  "maxLength": 100,
                  "pattern": "^[a-z][a-z0-9._-]*$"
                },
                "version": {
                  "type": ["integer", "null"],
                  "minimum": 1,
                  "maximum": 2147483647
                }
              }
            },
            "parameters": {
              "type": ["object", "null"],
              "additionalProperties": false,
              "properties": {
                "temperature": { "type": ["number", "null"], "minimum": 0, "maximum": 2 },
                "topP": { "type": ["number", "null"], "exclusiveMinimum": 0, "maximum": 1 },
                "maxOutputTokens": {
                  "type": ["integer", "null"],
                  "minimum": 1,
                  "maximum": 1000000
                },
                "reasoningEffort": {
                  "type": ["string", "null"],
                  "enum": ["none", "low", "medium", "high", "extra_high", null]
                },
                "reasoningOutput": {
                  "type": ["string", "null"],
                  "enum": ["none", "summary", "full", null]
                }
              }
            },
            "knowledge": {
              "type": ["object", "null"],
              "additionalProperties": false,
              "properties": {
                "ids": {
                  "type": ["array", "null"],
                  "maxItems": 100,
                  "items": {
                    "type": "integer",
                    "minimum": 1,
                    "maximum": 9223372036854775807
                  }
                },
                "recallEnabled": { "type": "boolean" },
                "topK": { "type": "integer", "minimum": 1, "maximum": 50 },
                "threshold": { "type": "number", "minimum": 0, "maximum": 1 },
                "noHitReply": { "type": ["string", "null"], "maxLength": 2000 },
                "strictNoHit": { "type": "boolean" },
                "rerankModelKey": {
                  "type": ["string", "null"],
                  "maxLength": 50,
                  "pattern": "^[a-z0-9][a-z0-9_-]*$"
                },
                "retrievalMode": { "type": ["string", "null"], "enum": ["prefetch", "agentic", null] },
                "agenticDepth": { "type": ["string", "null"], "enum": ["low", "medium", "high", null] }
              }
            },
            "skills": {
              "type": ["object", "null"],
              "additionalProperties": false,
              "properties": {
                "toolNames": {
                  "type": ["array", "null"],
                  "maxItems": 100,
                  "items": { "type": "string", "maxLength": 100 }
                },
                "mcpServerIds": {
                  "type": ["array", "null"],
                  "maxItems": 100,
                  "items": { "type": "string", "minLength": 1, "maxLength": 19, "pattern": "^[1-9][0-9]*$" }
                },
                "skillVersionIds": {
                  "type": ["array", "null"],
                  "maxItems": 50,
                  "items": { "type": "integer", "minimum": 1, "maximum": 9223372036854775807 }
                }
              }
            },
            "orchestration": {
              "type": ["object", "null"],
              "additionalProperties": false,
              "properties": {
                "maxMessages": { "type": "integer", "minimum": 1, "maximum": 200 },
                "maxContextChars": { "type": "integer", "minimum": 1000, "maximum": 1000000 },
                "subAgentIds": {
                  "type": ["array", "null"],
                  "maxItems": 20,
                  "items": { "type": "integer", "minimum": 1, "maximum": 9223372036854775807 }
                },
                "maxReferenceDepth": { "type": ["integer", "null"], "minimum": 1, "maximum": 8 }
              }
            },
            "orchestrationMode": {
              "type": ["string", "null"],
              "enum": ["config", "graph", null]
            },
            "workflow": {
              "type": ["object", "null"],
              "additionalProperties": false,
              "required": ["schemaVersion", "nodes", "edges"],
              "properties": {
                "schemaVersion": { "type": "integer", "minimum": 1, "maximum": 2147483647 },
                "nodes": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": ["nodeId", "type", "name"],
                    "properties": {
                      "nodeId": { "type": "string", "minLength": 1, "maxLength": 64 },
                      "type": { "type": "string", "minLength": 1, "maxLength": 64 },
                      "name": { "type": "string", "minLength": 1, "maxLength": 100 },
                      "params": {},
                      "displayName": { "type": ["string", "null"], "maxLength": 100 }
                    }
                  }
                },
                "edges": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": ["from", "to", "kind"],
                    "properties": {
                      "from": { "type": "string", "minLength": 1, "maxLength": 64 },
                      "to": { "type": "string", "minLength": 1, "maxLength": 64 },
                      "kind": { "type": "string", "minLength": 1, "maxLength": 32 },
                      "condition": { "type": ["string", "null"], "maxLength": 2000 },
                      "dataFrom": { "type": ["string", "null"], "maxLength": 64 }
                    }
                  }
                },
                "variables": {
                  "type": ["object", "null"],
                  "additionalProperties": {
                    "type": "object",
                    "additionalProperties": false,
                    "properties": {
                      "type": { "type": "string", "enum": ["string", "number", "boolean", "json"] },
                      "value": {}
                    }
                  }
                },
                "layout": {
                  "type": ["object", "null"],
                  "additionalProperties": {
                    "type": "object",
                    "additionalProperties": false,
                    "properties": {
                      "x": { "type": "integer" },
                      "y": { "type": "integer" }
                    }
                  }
                }
              }
            },
            "basic": {
              "type": ["object", "null"],
              "additionalProperties": false,
              "properties": {
                "openScript": { "type": ["string", "null"], "maxLength": 2000 },
                "openQuestions": {
                  "type": ["array", "null"],
                  "maxItems": 20,
                  "items": { "type": "string", "maxLength": 500 }
                },
                "commands": {
                  "type": ["array", "null"],
                  "maxItems": 20,
                  "items": { "type": "string", "maxLength": 100 }
                },
                "questionRecommend": {
                  "type": ["object", "null"],
                  "additionalProperties": false,
                  "properties": {
                    "enabled": { "type": "boolean" },
                    "prompt": { "type": ["string", "null"], "maxLength": 2000 }
                  }
                },
                "memory": {
                  "type": ["object", "null"],
                  "additionalProperties": false,
                  "properties": {
                    "enabled": { "type": "boolean" }
                  }
                },
                "backgroundImg": { "type": ["string", "null"], "maxLength": 500 },
                "chatMode": { "type": ["string", "null"], "enum": ["default", "plan", "ask", null] }
              }
            }
          }
        }
        """;

    public static JsonElement Create()
        => JsonElement.Parse(SchemaJson);
}
