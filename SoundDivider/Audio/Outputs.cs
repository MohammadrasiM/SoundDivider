using NAudio.CoreAudioApi;

namespace SoundDivider.Audio;

internal sealed record Output(string Id, string Name);

internal sealed record Outputs(Output? Primary, Output[] Others)
{
    public bool CanShare(string? primaryId, string? secondaryId) =>
        Primary is not null && Primary.Id == primaryId && primaryId != secondaryId &&
        Others.Any(output => output.Id == secondaryId);

    public static Outputs Read(MMDeviceEnumerator devices)
    {
        devices.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out var current);
        using var primary = current;
        using var active = devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        var outputs = new List<Output>();
        foreach (var endpoint in active)
        {
            using (endpoint)
                outputs.Add(new Output(endpoint.ID, endpoint.FriendlyName));
        }

        string? defaultId = primary?.ID;
        return new Outputs(outputs.Find(item => item.Id == defaultId),
            outputs.Where(item => item.Id != defaultId).OrderBy(item => item.Name).ToArray());
    }
}
