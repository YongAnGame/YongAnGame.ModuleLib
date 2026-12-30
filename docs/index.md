# YongAnGame.ModuleLib

> 文档内容由 AI 编写，如有问题请反馈

面向游戏 MOD 系统的通用模块库，提供配置加载、序列化、仓储管理等基础设施。

## 特性

- JSON / YAML 配置读写，统一使用 `IConfigSerializer`
- 按文件扩展名选择序列化器的 `IConfigSerializerFactory`
- 配置仓储 `IConfigRepository`：扫描目录、缓存配置、计算 SHA-256
- 标识符 `Id`：解析和比较 `ModId.ItemId:SubId`
- 仓储只依赖 `Microsoft.Extensions.Logging.ILogger`
- 通过 Polyfill 兼容 `netstandard2.0` 等旧目标框架

## 快速开始

```bash
dotnet add package YongAnGame.ModuleLib
```

```csharp
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using YongAnGame.ModuleLib.Features.Configs;
using YongAnGame.ModuleLib.Features.Serializers;

// 仓储依赖 Microsoft.Extensions.Logging.ILogger，不绑定具体日志框架
ILogger logger = NullLogger.Instance;

IConfigOptions options = new ConfigOptions(Path.Combine(AppContext.BaseDirectory, "Mods"));
IConfigSerializer serializer = new JsonConfigSerializer();

IConfigRepository repo = new ConfigRepository(logger, options, serializer, "example_mod");

// 分组类型必须是接口，目录名 = 接口名去掉首字母 I
repo.Add(typeof(ICharacterConfig), (typeof(CharacterData), isRoot: false));
repo.Load();

if (repo.TryGetValue<ICharacterConfig, CharacterData>("chestnut", out var data))
{
    Console.WriteLine(data.Name);
}
```

详见 [快速入门](articles/quickstart.md)。

## 文档导航

| 章节 | 内容 |
|------|------|
| [快速入门](articles/quickstart.md) | 安装、配置、读取、热重载 |
| [序列化器](articles/serialization.md) | JSON / YAML 序列化器的用法和扩展 |
| [配置仓储](articles/repository.md) | 加载、缓存、查询、卸载配置 |
| [标识符](articles/id.md) | `Id` 的格式、解析和比较方法 |
| [线程安全模型](articles/threading.md) | 各实现的并发行为 |
| [API 参考](api/YongAnGame.ModuleLib.Features.Configs.ConfigRepository.html) | 公开类型参考资料 |
| [贡献指南](CONTRIBUTING.md) | 开发流程与代码规范 |

## 支持的目标框架

| 框架 | 说明 |
|------|------|
| `net11.0` | 主目标 |
| `net10.0` | 功能与 net11.0 相同 |
| `net8.0` | 不使用 `Lock` 类型，其余功能相同 |
| `netstandard2.0` | 需 Polyfill + 兼容包 |
| `net48` | 需 Polyfill + 兼容包 |

## 许可证

LGPL-3.0-only License，见 [LICENSE](https://github.com/YongAnGame/YongAnGame.ModuleLib/blob/main/LICENSE)。
