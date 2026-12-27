using Neemle.ApiLite;

namespace PhoneDemo;

[ApiController("contacts")]
public sealed class ContactsController
{
    [Post("")]
    public Task<Outcome<NewContact>> Create(NewContact body) => Task.FromResult(Outcome<NewContact>.Ok(body));
}
