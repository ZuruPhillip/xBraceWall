# 在 WPF 模块中使用 JSON 编辑器

引用 `Station.Wpf` 后，为每个打开的文档创建一个 `JsonEditorViewModel`。控件使用自己的中英文资源和共享样式，无需注册 CNC 服务。

```xml
<editor:JsonEditorControl
    xmlns:editor="clr-namespace:Station.Wpf.JsonEditor;assembly=Station.Wpf"
    DataContext="{Binding Editor}" />
```

```csharp
using Station.Wpf.JsonEditor;

public JsonEditorViewModel Editor { get; } = new();

public void Open(string json) => Editor.LoadDocument(json);

public async Task SaveAsync(Func<string, Task> save)
{
    if (!Editor.TryGetDocument(out var json)) return;
    await save(json);
    Editor.LoadDocument(json);
}
```

模块负责检查读写权限、选择文档和保存数据。`TryGetDocument` 校验当前文本，成功时返回格式化的 JSON，失败时在控件中显示错误。保存失败时保留编辑内容。调用 `LoadDocument` 会替换当前文档并清除搜索、选择和修改标记。

构造函数可接收 `Func<string, string>` 定制树节点的字段显示名。导出的 JSON 始终使用原字段名。
