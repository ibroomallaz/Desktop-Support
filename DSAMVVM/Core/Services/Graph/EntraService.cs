using DSAMVVM.Core.Logging;
using DSAMVVM.MVVM.Model.Entra;
using Microsoft.Graph;
using Microsoft.Graph.Models;
using Microsoft.Graph.Models.ODataErrors;
using Microsoft.Kiota.Abstractions.Authentication;

namespace DSAMVVM.Core.Services.Graph
{
    /// <summary>
    /// Provides Microsoft Graph queries for Entra ID devices, owners/users, and group memberships.
    /// </summary>
    public class EntraService(IAuthenticationService authService) : IEntraService
    {
        public static readonly string[] RequiredDeviceScopes =
        [
            "Device.Read.All",
            "User.Read.All",
            "GroupMember.Read.All"
        ];

        private static readonly string[] DeviceSelectFields =
        [
            "id",
            "deviceId",
            "displayName",
            "operatingSystem",
            "operatingSystemVersion",
            "manufacturer",
            "model",
            "mdmAppId",
            "isManaged",
            "managementType",
            "enrollmentType",
            "deviceOwnership",
            "profileType",
            "trustType",
            "onPremisesSyncEnabled",
            "onPremisesLastSyncDateTime",
            "approximateLastSignInDateTime",
            "accountEnabled",
            "registrationDateTime"
        ];

        // Standard directory-backed User attributes supported on /users collection queries.
        // SharePoint User Profile properties (e.g., preferredName, aboutMe, skills) are intentionally excluded
        // because Graph routes them to SPO and fails /users?$filter with InvalidClientQueryException.
        private static readonly string[] UserSelectFields =
        [
            "id",
            "displayName",
            "userPrincipalName",
            "mail",
            "mailNickname",
            "givenName",
            "surname",
            "creationType",
            "externalUserState",
            "externalUserStateChangeDateTime",
            "accountEnabled",
            "preferredLanguage",
            "showInAddressList",
            "isResourceAccount",
            "jobTitle",
            "department",
            "companyName",
            "officeLocation",
            "employeeId",
            "employeeHireDate",
            "employeeLeaveDateTime",
            "employeeOrgData",
            "lastPasswordChangeDateTime",
            "onPremisesSyncEnabled",
            "onPremisesSamAccountName",
            "onPremisesDomainName",
            "onPremisesExtensionAttributes",
            "onPremisesProvisioningErrors",
            "assignedLicenses",
            "assignedPlans"
        ];

        private readonly IAuthenticationService _authService = authService ?? throw new ArgumentNullException(nameof(authService));

        private GraphServiceClient CreateGraphClient()
        {
            var tokenProvider = new InlineTokenProvider(_authService, RequiredDeviceScopes);
            var authProvider = new BaseBearerTokenAuthenticationProvider(tokenProvider);
            return new GraphServiceClient(authProvider);
        }

        /// <summary>
        /// Searches Microsoft Entra ID devices by display name prefix, Object ID, or Device ID, enriching each match
        /// with owners and direct/transitive group memberships.
        /// </summary>
        public async Task<EntraDeviceSearchResult> SearchDevicesAsync(string? query, CancellationToken cancellationToken = default)
        {
            var trimmed = (query ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                return new EntraDeviceSearchResult
                {
                    Query = string.Empty,
                    Exists = false,
                    ErrorMessage = "Device search query cannot be empty."
                };
            }

            try
            {
                var graphClient = CreateGraphClient();

                string filter = Guid.TryParse(trimmed, out var parsedGuid)
                    ? $"id eq '{parsedGuid}' or deviceId eq '{parsedGuid}'"
                    : $"startswith(displayName,'{EscapeODataString(trimmed)}')";

                var response = await graphClient.Devices.GetAsync(config =>
                {
                    config.QueryParameters.Filter = filter;
                    config.QueryParameters.Select = DeviceSelectFields;
                    config.QueryParameters.Top = 25;
                }, cancellationToken).ConfigureAwait(false);

                var devices = response?.Value ?? [];
                if (devices.Count == 0)
                {
                    return new EntraDeviceSearchResult
                    {
                        Query = trimmed,
                        Exists = false,
                        ErrorMessage = $"No Entra device found matching '{trimmed}'."
                    };
                }

                var enrichmentTasks = devices.Select(device => BuildDeviceInfoAsync(graphClient, device, cancellationToken));
                var enriched = await Task.WhenAll(enrichmentTasks).ConfigureAwait(false);

                var sorted = enriched
                    .OrderByDescending(d => string.Equals(d.DisplayName, trimmed, StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(d => d.Groups.Count > 0)
                    .ThenByDescending(d => d.Groups.Count)
                    .ThenByDescending(d => d.ApproximateLastSignInDateTime ?? DateTimeOffset.MinValue)
                    .ThenBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                return new EntraDeviceSearchResult
                {
                    Query = trimmed,
                    Exists = true,
                    Devices = sorted
                };
            }
            catch (ODataError ex)
            {
                string message = FormatODataError("Graph device query failed", ex);
                Log.Error("EntraService", message, ex);
                return new EntraDeviceSearchResult
                {
                    Query = trimmed,
                    Exists = false,
                    ErrorMessage = message
                };
            }
            catch (Exception ex)
            {
                Log.Error("EntraService", $"Entra device lookup failed for '{trimmed}'", ex);
                return new EntraDeviceSearchResult
                {
                    Query = trimmed,
                    Exists = false,
                    ErrorMessage = ex.Message
                };
            }
        }

        private static async Task<EntraDeviceInfo> BuildDeviceInfoAsync(
            GraphServiceClient graphClient,
            Device device,
            CancellationToken cancellationToken)
        {
            string objectId = device.Id ?? string.Empty;

            var info = new EntraDeviceInfo
            {
                ObjectId = objectId,
                DeviceId = device.DeviceId ?? string.Empty,
                DisplayName = device.DisplayName ?? string.Empty,
                OperatingSystem = device.OperatingSystem,
                OperatingSystemVersion = device.OperatingSystemVersion,
                Manufacturer = device.Manufacturer,
                Model = device.Model,
                MdmAppId = device.MdmAppId,
                MdmDisplayName = ResolveMdmDisplayName(device.MdmAppId, device.IsManaged, device.ManagementType),
                IsManaged = device.IsManaged,
                ManagementType = device.ManagementType,
                EnrollmentType = device.EnrollmentType,
                DeviceOwnership = device.DeviceOwnership,
                ProfileType = device.ProfileType,
                TrustType = device.TrustType,
                JoinTypeDisplay = FormatJoinType(device.TrustType),
                OnPremisesSyncEnabled = device.OnPremisesSyncEnabled,
                OnPremisesLastSyncDateTime = device.OnPremisesLastSyncDateTime,
                ApproximateLastSignInDateTime = device.ApproximateLastSignInDateTime,
                AccountEnabled = device.AccountEnabled,
                RegistrationDateTime = device.RegistrationDateTime
            };

            if (string.IsNullOrWhiteSpace(objectId))
            {
                return info;
            }

            var ownersTask = FetchOwnersAsync(graphClient, objectId, cancellationToken);
            var groupsTask = FetchGroupsAsync(graphClient, objectId, cancellationToken);

            await Task.WhenAll(ownersTask, groupsTask).ConfigureAwait(false);

            var (owners, ownerError) = ownersTask.Result;
            var (groups, groupError) = groupsTask.Result;

            info.Owners.AddRange(owners);
            info.OwnerLookupError = ownerError;
            info.Groups.AddRange(groups);
            info.GroupLookupError = groupError;

            return info;
        }

        private static async Task<(List<EntraDeviceOwnerInfo> Owners, string? Error)> FetchOwnersAsync(
            GraphServiceClient graphClient,
            string deviceObjectId,
            CancellationToken cancellationToken)
        {
            try
            {
                var owners = new List<EntraDeviceOwnerInfo>();
                var page = await graphClient.Devices[deviceObjectId].RegisteredOwners.GraphUser.GetAsync(config =>
                {
                    config.QueryParameters.Select = ["id", "displayName", "userPrincipalName", "mail"];
                }, cancellationToken).ConfigureAwait(false);

                if (page != null)
                {
                    var iterator = PageIterator<User, UserCollectionResponse>.CreatePageIterator(
                        graphClient,
                        page,
                        user =>
                        {
                            owners.Add(MapUser(user));
                            return true;
                        });

                    await iterator.IterateAsync(cancellationToken).ConfigureAwait(false);
                }

                return (owners, null);
            }
            catch (ODataError ex)
            {
                string err = FormatODataError("Owner lookup failed", ex);
                Log.Warn("EntraService", $"{deviceObjectId}: {err}");
                return ([], err);
            }
            catch (Exception ex)
            {
                Log.Warn("EntraService", $"{deviceObjectId}: Owner lookup failed - {ex.Message}");
                return ([], ex.Message);
            }
        }

        private static EntraDeviceOwnerInfo MapUser(User user) => new()
        {
            ObjectId = user.Id ?? string.Empty,
            DisplayName = user.DisplayName ?? string.Empty,
            UserPrincipalName = user.UserPrincipalName,
            Mail = user.Mail
        };

        private static async Task<(List<EntraDeviceGroupInfo> Groups, string? Error)> FetchGroupsAsync(
            GraphServiceClient graphClient,
            string deviceObjectId,
            CancellationToken cancellationToken)
        {
            try
            {
                var directIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var directPage = await graphClient.Devices[deviceObjectId].MemberOf.GraphGroup.GetAsync(config =>
                {
                    config.QueryParameters.Select = ["id"];
                    config.QueryParameters.Top = 999;
                }, cancellationToken).ConfigureAwait(false);

                if (directPage != null)
                {
                    var directIterator = PageIterator<Group, GroupCollectionResponse>.CreatePageIterator(
                        graphClient,
                        directPage,
                        g =>
                        {
                            if (!string.IsNullOrWhiteSpace(g.Id))
                            {
                                directIds.Add(g.Id);
                            }
                            return true;
                        });

                    await directIterator.IterateAsync(cancellationToken).ConfigureAwait(false);
                }

                var groups = new List<EntraDeviceGroupInfo>();
                var transitivePage = await graphClient.Devices[deviceObjectId].TransitiveMemberOf.GraphGroup.GetAsync(config =>
                {
                    config.QueryParameters.Select =
                    [
                        "id",
                        "displayName",
                        "description",
                        "groupTypes",
                        "onPremisesSyncEnabled",
                        "securityEnabled",
                        "mailEnabled"
                    ];
                    config.QueryParameters.Top = 999;
                }, cancellationToken).ConfigureAwait(false);

                if (transitivePage != null)
                {
                    var transitiveIterator = PageIterator<Group, GroupCollectionResponse>.CreatePageIterator(
                        graphClient,
                        transitivePage,
                        g =>
                        {
                            string id = g.Id ?? string.Empty;
                            bool isDynamic = g.GroupTypes?.Any(t => string.Equals(t, "DynamicMembership", StringComparison.OrdinalIgnoreCase)) == true;
                            bool isM365 = g.GroupTypes?.Any(t => string.Equals(t, "Unified", StringComparison.OrdinalIgnoreCase)) == true;

                            groups.Add(new EntraDeviceGroupInfo
                            {
                                ObjectId = id,
                                DisplayName = g.DisplayName ?? "(Unnamed Group)",
                                Description = g.Description,
                                IsDirect = directIds.Contains(id),
                                IsDynamic = isDynamic,
                                IsSyncedFromOnPrem = g.OnPremisesSyncEnabled == true,
                                SecurityEnabled = g.SecurityEnabled,
                                MailEnabled = g.MailEnabled,
                                GroupTypeLabel = ResolveGroupTypeLabel(isM365, g.SecurityEnabled, g.MailEnabled)
                            });
                            return true;
                        });

                    await transitiveIterator.IterateAsync(cancellationToken).ConfigureAwait(false);
                }

                groups.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
                return (groups, null);
            }
            catch (ODataError ex)
            {
                string err = FormatODataError("Group lookup failed", ex);
                Log.Warn("EntraService", $"{deviceObjectId}: {err}");
                return ([], err);
            }
            catch (Exception ex)
            {
                Log.Warn("EntraService", $"{deviceObjectId}: Group lookup failed - {ex.Message}");
                return ([], ex.Message);
            }
        }
        
        // USER SEARCH


        /// <summary>
        /// Searches Microsoft Entra ID users by Object ID, UPN/email, NetID, or display/given/surname prefix,
        /// with an eventual-consistency fallback on <c>onPremisesSamAccountName</c>.
        /// Enriches up to 10 matches concurrently with licenses, devices, and groups.
        /// </summary>
        public async Task<EntraUserSearchResult> SearchUsersAsync(string? query, CancellationToken cancellationToken = default)
        {
            var trimmed = (query ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                return new EntraUserSearchResult
                {
                    Query = string.Empty,
                    Exists = false,
                    ErrorMessage = "User search query cannot be empty."
                };
            }

            try
            {
                var graphClient = CreateGraphClient();
                string escaped = EscapeODataString(trimmed);

                bool isGuid = Guid.TryParse(trimmed, out var parsedGuid);
                string filter = isGuid
                    ? $"id eq '{parsedGuid}'"
                    : trimmed.Contains('@')
                        ? $"userPrincipalName eq '{escaped}' or mail eq '{escaped}' or startswith(userPrincipalName,'{escaped}') or startswith(mail,'{escaped}')"
                        : $"mailNickname eq '{escaped}' or startswith(userPrincipalName,'{escaped}') or startswith(mail,'{escaped}') or startswith(displayName,'{escaped}') or startswith(givenName,'{escaped}') or startswith(surname,'{escaped}')";

                var response = await graphClient.Users.GetAsync(config =>
                {
                    config.QueryParameters.Filter = filter;
                    config.QueryParameters.Select = UserSelectFields;
                    config.QueryParameters.Top = 25;
                }, cancellationToken).ConfigureAwait(false);

                var users = response?.Value ?? [];

                if (users.Count == 0 && !isGuid && !trimmed.Contains('@'))
                {
                    try
                    {
                        var samResponse = await graphClient.Users.GetAsync(config =>
                        {
                            config.Headers.Add("ConsistencyLevel", "eventual");
                            config.QueryParameters.Count = true;
                            config.QueryParameters.Filter = $"onPremisesSamAccountName eq '{escaped}'";
                            config.QueryParameters.Select = UserSelectFields;
                            config.QueryParameters.Top = 25;
                        }, cancellationToken).ConfigureAwait(false);

                        users = samResponse?.Value ?? [];
                    }
                    catch (Exception samEx)
                    {
                        Log.Warn("EntraService", $"onPremisesSamAccountName fallback failed for '{trimmed}': {samEx.Message}");
                    }
                }

                if (users.Count == 0)
                {
                    return new EntraUserSearchResult
                    {
                        Query = trimmed,
                        Exists = false,
                        ErrorMessage = $"No Entra user found matching '{trimmed}'."
                    };
                }

                var orderedCandidates = users
                    .OrderByDescending(u => IsExactUserMatch(u, trimmed))
                    .ThenByDescending(u => u.AccountEnabled != false)
                    .ThenBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .Take(10)
                    .ToList();

                var enrichmentTasks = orderedCandidates.Select(u => BuildUserInfoAsync(graphClient, u, cancellationToken));
                var enriched = (await Task.WhenAll(enrichmentTasks).ConfigureAwait(false)).ToList();

                return new EntraUserSearchResult
                {
                    Query = trimmed,
                    Exists = true,
                    Users = enriched
                };
            }
            catch (ODataError ex)
            {
                string message = FormatODataError("Graph user query failed", ex);
                Log.Error("EntraService", message, ex);
                return new EntraUserSearchResult
                {
                    Query = trimmed,
                    Exists = false,
                    ErrorMessage = message
                };
            }
            catch (Exception ex)
            {
                Log.Error("EntraService", $"Entra user lookup failed for '{trimmed}'", ex);
                return new EntraUserSearchResult
                {
                    Query = trimmed,
                    Exists = false,
                    ErrorMessage = ex.Message
                };
            }
        }

        private static bool IsExactUserMatch(User u, string query) =>
            string.Equals(u.Id, query, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(u.UserPrincipalName, query, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(u.Mail, query, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(u.MailNickname, query, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(u.OnPremisesSamAccountName, query, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(u.DisplayName, query, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Maps scalar Graph user attributes and fans out concurrent lookups for licenses, devices, and groups.
        /// </summary>
        private static async Task<EntraUserInfo> BuildUserInfoAsync(
            GraphServiceClient graphClient,
            User user,
            CancellationToken cancellationToken)
        {
            string objectId = user.Id ?? string.Empty;

            var info = new EntraUserInfo
            {
                ObjectId = objectId,
                DisplayName = user.DisplayName ?? string.Empty,
                UserPrincipalName = user.UserPrincipalName ?? string.Empty,
                Mail = user.Mail,
                MailNickname = user.MailNickname,
                GivenName = user.GivenName,
                Surname = user.Surname,
                CreationType = user.CreationType,
                ExternalUserState = user.ExternalUserState,
                ExternalUserStateChangeDateTime = user.ExternalUserStateChangeDateTime,
                AccountEnabled = user.AccountEnabled,
                PreferredLanguage = user.PreferredLanguage,
                ShowInAddressList = user.ShowInAddressList,
                IsResourceAccount = user.IsResourceAccount,

                JobTitle = user.JobTitle,
                Department = user.Department,
                CompanyName = user.CompanyName,
                OfficeLocation = user.OfficeLocation,
                EmployeeId = user.EmployeeId,
                EmployeeHireDate = user.EmployeeHireDate,
                EmployeeLeaveDateTime = user.EmployeeLeaveDateTime,
                OrgDivision = user.EmployeeOrgData?.Division,
                OrgCostCenter = user.EmployeeOrgData?.CostCenter,

                LastPasswordChangeDateTime = user.LastPasswordChangeDateTime,

                OnPremisesSyncEnabled = user.OnPremisesSyncEnabled,
                OnPremisesSamAccountName = user.OnPremisesSamAccountName,
                OnPremisesDomainName = user.OnPremisesDomainName,
                ExtensionAttributes = ExtractExtensionAttributes(user.OnPremisesExtensionAttributes),
                ProvisioningErrors = FormatProvisioningErrors(user.OnPremisesProvisioningErrors),

                AssignedLicenseCount = user.AssignedLicenses?.Count ?? 0,
                AssignedPlans = FormatAssignedPlans(user.AssignedPlans)
            };

            if (string.IsNullOrWhiteSpace(objectId))
            {
                return info;
            }

            var licensesTask = FetchUserLicenseDetailsAsync(graphClient, objectId, cancellationToken);
            var ownedDevicesTask = FetchUserOwnedDevicesAsync(graphClient, objectId, cancellationToken);
            var registeredDevicesTask = FetchUserRegisteredDevicesAsync(graphClient, objectId, cancellationToken);
            var groupsTask = FetchUserGroupsAsync(graphClient, objectId, cancellationToken);

            await Task.WhenAll(
                licensesTask,
                ownedDevicesTask,
                registeredDevicesTask,
                groupsTask).ConfigureAwait(false);

            (List<EntraUserLicenseInfo> licenses, string? licenseErr) = licensesTask.Result;
            info.Licenses.AddRange(licenses);
            info.LicenseLookupError = licenseErr;

            (List<EntraUserDeviceRef> owned, string? ownedErr) = ownedDevicesTask.Result;
            info.OwnedDevices.AddRange(owned);
            info.OwnedDevicesLookupError = ownedErr;

            (List<EntraUserDeviceRef> registered, string? regErr) = registeredDevicesTask.Result;
            info.RegisteredDevices.AddRange(registered);
            info.RegisteredDevicesLookupError = regErr;

            (List<EntraDeviceGroupInfo> groups, string? groupErr) = groupsTask.Result;
            info.Groups.AddRange(groups);
            info.GroupLookupError = groupErr;

            return info;
        }

        private static async Task<(List<EntraUserLicenseInfo> Licenses, string? Error)> FetchUserLicenseDetailsAsync(
            GraphServiceClient graphClient,
            string userId,
            CancellationToken cancellationToken)
        {
            try
            {
                var licenses = new List<EntraUserLicenseInfo>();
                var page = await graphClient.Users[userId].LicenseDetails.GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

                if (page != null)
                {
                    var iterator = PageIterator<LicenseDetails, LicenseDetailsCollectionResponse>.CreatePageIterator(
                        graphClient,
                        page,
                        ld =>
                        {
                            var enabled = ld.ServicePlans?
                                .Where(p => !string.Equals(p.ProvisioningStatus, "Disabled", StringComparison.OrdinalIgnoreCase))
                                .Select(p => p.ServicePlanName ?? p.ServicePlanId?.ToString() ?? "Plan")
                                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                                .ToList() ?? [];

                            var disabled = ld.ServicePlans?
                                .Where(p => string.Equals(p.ProvisioningStatus, "Disabled", StringComparison.OrdinalIgnoreCase))
                                .Select(p => p.ServicePlanName ?? p.ServicePlanId?.ToString() ?? "Plan")
                                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                                .ToList() ?? [];

                            licenses.Add(new EntraUserLicenseInfo
                            {
                                SkuPartNumber = ld.SkuPartNumber ?? ld.SkuId?.ToString() ?? "Unknown SKU",
                                SkuId = ld.SkuId?.ToString() ?? string.Empty,
                                EnabledPlans = enabled,
                                DisabledPlans = disabled
                            });
                            return true;
                        });

                    await iterator.IterateAsync(cancellationToken).ConfigureAwait(false);
                }

                licenses.Sort((a, b) => string.Compare(a.SkuPartNumber, b.SkuPartNumber, StringComparison.OrdinalIgnoreCase));
                return (licenses, null);
            }
            catch (ODataError ex)
            {
                string err = FormatODataError("License details lookup failed", ex);
                Log.Warn("EntraService", $"{userId}: {err}");
                return ([], err);
            }
            catch (Exception ex)
            {
                Log.Warn("EntraService", $"{userId}: License details lookup failed - {ex.Message}");
                return ([], ex.Message);
            }
        }

        private static async Task<(List<EntraUserDeviceRef> Devices, string? Error)> FetchUserOwnedDevicesAsync(
            GraphServiceClient graphClient,
            string userId,
            CancellationToken cancellationToken)
        {
            try
            {
                var devices = new List<EntraUserDeviceRef>();
                var page = await graphClient.Users[userId].OwnedDevices.GraphDevice.GetAsync(config =>
                {
                    config.QueryParameters.Select =
                    [
                        "id", "deviceId", "displayName", "operatingSystem",
                        "operatingSystemVersion", "trustType", "isManaged",
                        "accountEnabled", "approximateLastSignInDateTime"
                    ];
                    config.QueryParameters.Top = 999;
                }, cancellationToken).ConfigureAwait(false);

                if (page != null)
                {
                    var iterator = PageIterator<Device, DeviceCollectionResponse>.CreatePageIterator(
                        graphClient,
                        page,
                        d =>
                        {
                            devices.Add(MapUserDeviceRef(d));
                            return true;
                        });

                    await iterator.IterateAsync(cancellationToken).ConfigureAwait(false);
                }

                devices.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
                return (devices, null);
            }
            catch (ODataError ex)
            {
                string err = FormatODataError("Owned devices lookup failed", ex);
                Log.Warn("EntraService", $"{userId}: {err}");
                return ([], err);
            }
            catch (Exception ex)
            {
                Log.Warn("EntraService", $"{userId}: Owned devices lookup failed - {ex.Message}");
                return ([], ex.Message);
            }
        }

        private static async Task<(List<EntraUserDeviceRef> Devices, string? Error)> FetchUserRegisteredDevicesAsync(
            GraphServiceClient graphClient,
            string userId,
            CancellationToken cancellationToken)
        {
            try
            {
                var devices = new List<EntraUserDeviceRef>();
                var page = await graphClient.Users[userId].RegisteredDevices.GraphDevice.GetAsync(config =>
                {
                    config.QueryParameters.Select =
                    [
                        "id", "deviceId", "displayName", "operatingSystem",
                        "operatingSystemVersion", "trustType", "isManaged",
                        "accountEnabled", "approximateLastSignInDateTime"
                    ];
                    config.QueryParameters.Top = 999;
                }, cancellationToken).ConfigureAwait(false);

                if (page != null)
                {
                    var iterator = PageIterator<Device, DeviceCollectionResponse>.CreatePageIterator(
                        graphClient,
                        page,
                        d =>
                        {
                            devices.Add(MapUserDeviceRef(d));
                            return true;
                        });

                    await iterator.IterateAsync(cancellationToken).ConfigureAwait(false);
                }

                devices.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
                return (devices, null);
            }
            catch (ODataError ex)
            {
                string err = FormatODataError("Registered devices lookup failed", ex);
                Log.Warn("EntraService", $"{userId}: {err}");
                return ([], err);
            }
            catch (Exception ex)
            {
                Log.Warn("EntraService", $"{userId}: Registered devices lookup failed - {ex.Message}");
                return ([], ex.Message);
            }
        }

        private static async Task<(List<EntraDeviceGroupInfo> Groups, string? Error)> FetchUserGroupsAsync(
            GraphServiceClient graphClient,
            string userId,
            CancellationToken cancellationToken)
        {
            try
            {
                var directIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var directPage = await graphClient.Users[userId].MemberOf.GraphGroup.GetAsync(config =>
                {
                    config.QueryParameters.Select = ["id"];
                    config.QueryParameters.Top = 999;
                }, cancellationToken).ConfigureAwait(false);

                if (directPage != null)
                {
                    var directIterator = PageIterator<Group, GroupCollectionResponse>.CreatePageIterator(
                        graphClient,
                        directPage,
                        g =>
                        {
                            if (!string.IsNullOrWhiteSpace(g.Id))
                            {
                                directIds.Add(g.Id);
                            }
                            return true;
                        });

                    await directIterator.IterateAsync(cancellationToken).ConfigureAwait(false);
                }

                var groups = new List<EntraDeviceGroupInfo>();
                var transitivePage = await graphClient.Users[userId].TransitiveMemberOf.GraphGroup.GetAsync(config =>
                {
                    config.QueryParameters.Select =
                    [
                        "id",
                        "displayName",
                        "description",
                        "groupTypes",
                        "onPremisesSyncEnabled",
                        "securityEnabled",
                        "mailEnabled"
                    ];
                    config.QueryParameters.Top = 999;
                }, cancellationToken).ConfigureAwait(false);

                if (transitivePage != null)
                {
                    var transitiveIterator = PageIterator<Group, GroupCollectionResponse>.CreatePageIterator(
                        graphClient,
                        transitivePage,
                        g =>
                        {
                            string id = g.Id ?? string.Empty;
                            bool isDynamic = g.GroupTypes?.Any(t => string.Equals(t, "DynamicMembership", StringComparison.OrdinalIgnoreCase)) == true;
                            bool isM365 = g.GroupTypes?.Any(t => string.Equals(t, "Unified", StringComparison.OrdinalIgnoreCase)) == true;

                            groups.Add(new EntraDeviceGroupInfo
                            {
                                ObjectId = id,
                                DisplayName = g.DisplayName ?? "(Unnamed Group)",
                                Description = g.Description,
                                IsDirect = directIds.Contains(id),
                                IsDynamic = isDynamic,
                                IsSyncedFromOnPrem = g.OnPremisesSyncEnabled == true,
                                SecurityEnabled = g.SecurityEnabled,
                                MailEnabled = g.MailEnabled,
                                GroupTypeLabel = ResolveGroupTypeLabel(isM365, g.SecurityEnabled, g.MailEnabled)
                            });
                            return true;
                        });

                    await transitiveIterator.IterateAsync(cancellationToken).ConfigureAwait(false);
                }

                groups.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
                return (groups, null);
            }
            catch (ODataError ex)
            {
                string err = FormatODataError("User group lookup failed", ex);
                Log.Warn("EntraService", $"{userId}: {err}");
                return ([], err);
            }
            catch (Exception ex)
            {
                Log.Warn("EntraService", $"{userId}: User group lookup failed - {ex.Message}");
                return ([], ex.Message);
            }
        }

        private static EntraUserDeviceRef MapUserDeviceRef(Device d) => new()
        {
            ObjectId = d.Id ?? string.Empty,
            DeviceId = d.DeviceId ?? string.Empty,
            DisplayName = d.DisplayName ?? d.Id ?? "(Unnamed Device)",
            OperatingSystem = d.OperatingSystem,
            OperatingSystemVersion = d.OperatingSystemVersion,
            JoinTypeDisplay = FormatJoinType(d.TrustType),
            IsManaged = d.IsManaged,
            AccountEnabled = d.AccountEnabled,
            ApproximateLastSignInDateTime = d.ApproximateLastSignInDateTime
        };

        private static List<EntraNameValuePair> ExtractExtensionAttributes(OnPremisesExtensionAttributes? ext)
        {
            if (ext == null) return [];
            var pairs = new (string Name, string? Value)[]
            {
                ("extensionAttribute1", ext.ExtensionAttribute1),
                ("extensionAttribute2", ext.ExtensionAttribute2),
                ("extensionAttribute3", ext.ExtensionAttribute3),
                ("extensionAttribute4", ext.ExtensionAttribute4),
                ("extensionAttribute5", ext.ExtensionAttribute5),
                ("extensionAttribute6", ext.ExtensionAttribute6),
                ("extensionAttribute7", ext.ExtensionAttribute7),
                ("extensionAttribute8", ext.ExtensionAttribute8),
                ("extensionAttribute9", ext.ExtensionAttribute9),
                ("extensionAttribute10", ext.ExtensionAttribute10),
                ("extensionAttribute11", ext.ExtensionAttribute11),
                ("extensionAttribute12", ext.ExtensionAttribute12),
                ("extensionAttribute13", ext.ExtensionAttribute13),
                ("extensionAttribute14", ext.ExtensionAttribute14),
                ("extensionAttribute15", ext.ExtensionAttribute15)
            };

            return pairs
                .Where(p => !string.IsNullOrWhiteSpace(p.Value))
                .Select(p => new EntraNameValuePair { Name = p.Name, Value = p.Value! })
                .ToList();
        }

        private static List<string> FormatProvisioningErrors(List<OnPremisesProvisioningError>? errors)
        {
            if (errors == null || errors.Count == 0) return [];
            return errors
                .Select(e => $"{e.Category}: {e.PropertyCausingError} = {e.Value} ({e.OccurredDateTime?.ToLocalTime():g})")
                .ToList();
        }

        private static List<string> FormatAssignedPlans(List<AssignedPlan>? plans)
        {
            if (plans == null || plans.Count == 0) return [];
            return plans
                .Where(p => !string.IsNullOrWhiteSpace(p.Service))
                .Select(p => $"{p.Service} ({p.CapabilityStatus})")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static string ResolveGroupTypeLabel(bool isM365, bool? securityEnabled, bool? mailEnabled)
        {
            if (isM365) return "M365";
            if (securityEnabled == true && mailEnabled == true) return "Mail-Enabled Security";
            if (securityEnabled == true) return "Security";
            if (mailEnabled == true) return "Distribution";
            return "Group";
        }

        private static string EscapeODataString(string input) => input.Replace("'", "''");

        private static string FormatODataError(string prefix, ODataError ex)
        {
            string code = ex.Error?.Code ?? "ODataError";
            string msg = ex.Error?.Message ?? ex.Message;
            return $"{prefix}: [{code}] {msg}";
        }

        private static string FormatJoinType(string? trustType) => trustType switch
        {
            "ServerAd" => "Hybrid Entra Joined",
            "AzureAd" => "Entra Joined",
            "Workplace" => "Entra Registered",
            null or "" => "Unknown",
            _ => trustType
        };

        private static string ResolveMdmDisplayName(string? mdmAppId, bool? isManaged, string? managementType)
        {
            string appLabel = mdmAppId switch
            {
                "0000000a-0000-0000-c000-000000000000" => "Microsoft Intune",
                "00000003-0000-0ff1-ce00-000000000000" => "Microsoft Exchange / O365 Mobile",
                null or "" => isManaged == true ? "Managed (No MDM App ID)" : "None",
                _ => mdmAppId
            };

            if (!string.IsNullOrWhiteSpace(managementType))
            {
                return $"{appLabel} ({managementType})";
            }

            return appLabel;
        }
    }
}
