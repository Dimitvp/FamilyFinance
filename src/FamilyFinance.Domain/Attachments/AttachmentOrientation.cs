using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.Attachments;

/// <summary>
/// How far to turn a stored photo so it shows upright. Photos exported from Money Manager often lie sideways
/// with nothing in the file saying so; the user turns them once and the app remembers. The file itself is untouched.
/// </summary>
public sealed class AttachmentOrientation
{
    public AttachmentOrientation(string key)
    {
        Key = Guard.NotBlank(key, nameof(key));
    }

    /// <summary>The attachment's key in the store.</summary>
    public string Key { get; private set; }

    /// <summary>Clockwise turn: 0, 90, 180 or 270.</summary>
    public int Degrees { get; private set; }

    /// <summary>Turns a quarter clockwise; four turns bring it back.</summary>
    public void RotateClockwise() => Degrees = (Degrees + 90) % 360;
}
