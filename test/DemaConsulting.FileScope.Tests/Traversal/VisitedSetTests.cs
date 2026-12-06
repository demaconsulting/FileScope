namespace DemaConsulting.FileScope.Tests.Traversal;

/// <summary>
///     Unit tests of the VisitedSet unit.
/// </summary>
public class VisitedSetTests
{
    /// <summary>
    ///     Validates that an identity can be entered once and is refused the second time, while another identity on the
    ///     same volume, or the same file identifier on another volume, is new.
    /// </summary>
    [Fact]
    public void VisitedSet_TryEnter_SameIdentityTwice_SecondFalse()
    {
        // Arrange
        var visited = new VisitedSet();
        var identity = new FileIdentity(1, 42);

        // Act
        var first = visited.TryEnter(identity);
        var second = visited.TryEnter(new FileIdentity(1, 42));
        var sibling = visited.TryEnter(new FileIdentity(1, 43));
        var otherVolume = visited.TryEnter(new FileIdentity(2, 42));

        // Assert
        Assert.True(first);
        Assert.False(second);
        Assert.True(sibling);
        Assert.True(otherVolume);
        Assert.Equal(3, visited.Count);
    }
}
