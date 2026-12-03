namespace DSAMVVM.MVVM.Model.Entra
{
    /// <summary>
    /// Represents the result of a Microsoft Graph Entra ID user search query.
    /// </summary>
    public class EntraUserSearchResult
    {
        public string Query { get; init; } = string.Empty;
        public bool Exists { get; init; }
        public List<EntraUserInfo> Users { get; init; } = [];
        public string? ErrorMessage { get; init; }
    }

    /// <summary>
    /// Microsoft Entra ID user profile, password, on-prem AD sync, license, device, and group snapshot.
    /// </summary>
    public class EntraUserInfo
    {
        // Core Identity
        public string ObjectId { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public string UserPrincipalName { get; init; } = string.Empty;
        public string? Mail { get; init; }
        public string? MailNickname { get; init; }
        public string? GivenName { get; init; }
        public string? Surname { get; init; }
        public string? CreationType { get; init; }
        public string? ExternalUserState { get; init; }
        public DateTimeOffset? ExternalUserStateChangeDateTime { get; init; }
        public bool? AccountEnabled { get; init; }
        public string? PreferredLanguage { get; init; }
        public bool? ShowInAddressList { get; init; }
        public bool? IsResourceAccount { get; init; }

        // Employment & Organization
        public string? JobTitle { get; init; }
        public string? Department { get; init; }
        public string? CompanyName { get; init; }
        public string? OfficeLocation { get; init; }
        public string? EmployeeId { get; init; }
        public DateTimeOffset? EmployeeHireDate { get; init; }
        public DateTimeOffset? EmployeeLeaveDateTime { get; init; }
        public string? OrgDivision { get; init; }
        public string? OrgCostCenter { get; init; }

        // Security & Passwords
        public DateTimeOffset? LastPasswordChangeDateTime { get; init; }

        // On-Premises AD Sync
        public bool? OnPremisesSyncEnabled { get; init; }
        public string? OnPremisesSamAccountName { get; init; }
        public string? OnPremisesDomainName { get; init; }
        public List<EntraNameValuePair> ExtensionAttributes { get; init; } = [];
        public List<string> ProvisioningErrors { get; init; } = [];

        // Licenses & Plans
        public int AssignedLicenseCount { get; init; }
        public List<EntraUserLicenseInfo> Licenses { get; init; } = [];
        public List<string> AssignedPlans { get; init; } = [];
        public string? LicenseLookupError { get; set; }

        // Devices & Groups
        public List<EntraUserDeviceRef> OwnedDevices { get; init; } = [];
        public string? OwnedDevicesLookupError { get; set; }

        public List<EntraUserDeviceRef> RegisteredDevices { get; init; } = [];
        public string? RegisteredDevicesLookupError { get; set; }

        public List<EntraDeviceGroupInfo> Groups { get; init; } = [];
        public string? GroupLookupError { get; set; }
    }

    /// <summary>
    /// Key-value pair used for displaying indexed extension attributes.
    /// </summary>
    public class EntraNameValuePair
    {
        public string Name { get; init; } = string.Empty;
        public string Value { get; init; } = string.Empty;
    }

    /// <summary>
    /// Represents an assigned Microsoft 365 / Entra license SKU and its service plan breakdown.
    /// </summary>
    public class EntraUserLicenseInfo
    {
        public string SkuPartNumber { get; init; } = string.Empty;
        public string SkuId { get; init; } = string.Empty;
        public List<string> EnabledPlans { get; init; } = [];
        public List<string> DisabledPlans { get; init; } = [];
        public string Summary => $"{SkuPartNumber} ({EnabledPlans.Count} enabled" +
                                 (DisabledPlans.Count > 0 ? $", {DisabledPlans.Count} disabled)" : ")");
    }

    /// <summary>
    /// Lightweight Entra ID device reference for user owned and registered device lists.
    /// </summary>
    public class EntraUserDeviceRef
    {
        public string ObjectId { get; init; } = string.Empty;
        public string DeviceId { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public string? OperatingSystem { get; init; }
        public string? OperatingSystemVersion { get; init; }
        public string JoinTypeDisplay { get; init; } = "Unknown";
        public bool? IsManaged { get; init; }
        public bool? AccountEnabled { get; init; }
        public DateTimeOffset? ApproximateLastSignInDateTime { get; init; }
    }
}
