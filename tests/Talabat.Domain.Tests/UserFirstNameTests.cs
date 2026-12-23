using Talabat.Domain.Aggregates.Users;

namespace Talabat.Domain.Tests;

public sealed class UserFirstNameTests
{
    // One rule for every contract that may send a person's first name but not their full name (Phase 6b, B1 and B2).
    [Theory]
    [InlineData("Omar Farouk", "Omar")]
    [InlineData("Mona Adel Hassan", "Mona")]
    [InlineData("Mostafa", "Mostafa")]
    [InlineData("  Omar   Farouk ", "Omar")]
    public void First_name_is_the_full_name_up_to_its_first_space(string fullName, string expected)
    {
        var user = User.Register("person@example.com", "person@example.com", fullName);

        Assert.Equal(expected, user.GetFirstName());
    }
}
