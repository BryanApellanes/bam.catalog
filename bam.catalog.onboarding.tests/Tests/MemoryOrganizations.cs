using Bam.Encryption;
using Bam.Protocol.Data;
using Bam.Protocol.Data.Common;
using Bam.Protocol.Data.Profile;
using Bam.Protocol.Profile;
using Bam.Protocol.Profile.Registration;

namespace Bam.Catalog.Onboarding.Tests;

/// <summary>
/// Organizations in memory, behaving as bam.protocol will after name claims (story 2, bam.protocol#356): deleting an
/// organization during an undo leaves its handle held by the claim, not retired, so a corrected order for the same
/// handle can register it again. Today's profile store retires every deleted handle (bam.protocol#345), so the
/// same-handle correction can only be shown against this. Only the organization members work.
/// </summary>
internal sealed class MemoryOrganizations : IProfileManager
{
    private readonly Dictionary<string, OrganizationData> _organizations = new Dictionary<string, OrganizationData>(StringComparer.Ordinal);

    public int Registrations { get; private set; }

    public OrganizationData RegisterOrganization(OrganizationRegistrationData organizationRegistrationData)
    {
        if (_organizations.ContainsKey(organizationRegistrationData.Handle))
        {
            throw new InvalidOperationException($"{organizationRegistrationData.Handle} exists.");
        }
        OrganizationData organization = new OrganizationData { Handle = organizationRegistrationData.Handle, Name = organizationRegistrationData.Name, People = new List<PersonData>() };
        _organizations[organization.Handle] = organization;
        Registrations++;
        return organization;
    }

    public bool IsRetiredOrganizationHandle(string handle) => false;

    public OrganizationData FindOrganizationByHandle(string handle) =>
        _organizations.TryGetValue(handle, out OrganizationData? organization) ? organization : null!;

    public bool RemoveOrganization(string handle) => _organizations.Remove(handle);

    public IProfile RegisterPersonProfile(PersonRegistrationData personRegistrationData) => throw new NotSupportedException();

    public IProfile RegisterDeviceProfile(DeviceRegistrationData deviceRegistrationData, string personHandle) => throw new NotSupportedException();

    public DeviceData FindDeviceByHandle(string handle) => throw new NotSupportedException();

    public AgentData RegisterAgent(AgentRegistrationData agentRegistrationData) => throw new NotSupportedException();

    public AgentData FindAgentByHandle(string handle) => throw new NotSupportedException();

    public IProfile GetProfile(string handle, bool createIfNotExists = false) => throw new NotSupportedException();

    public IProfile CreateProfile() => throw new NotSupportedException();

    public IProfile FindProfileByHandle(string handle) => throw new NotSupportedException();

    public IProfile FindProfileByPublicKey(string publicKeyPemSha) => throw new NotSupportedException();

    public IProfile FindProfileByPublicKey(IPublicKey publicKey) => throw new NotSupportedException();

    public IProfile FindProfileByPublicKeyPem(string publicKeyPem) => throw new NotSupportedException();
}
