namespace SdzDiskHelm.Windows.Changes;

public static class TaskService
{
    public static dynamic Connect()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service")
            ?? throw new InvalidOperationException("任务计划服务不可用。");
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        return service;
    }

    public static dynamic GetTask(dynamic service, string fullPath)
    {
        var trimmed = fullPath.TrimStart('\\');
        var lastSlash = trimmed.LastIndexOf('\\');
        var folderPath = lastSlash < 0 ? "\\" : "\\" + trimmed[..lastSlash];
        var taskName = lastSlash < 0 ? trimmed : trimmed[(lastSlash + 1)..];
        dynamic folder = service.GetFolder(folderPath);
        return folder.GetTask(taskName);
    }
}
