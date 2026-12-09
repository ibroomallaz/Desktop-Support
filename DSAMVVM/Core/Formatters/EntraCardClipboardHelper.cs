using DSAMVVM.MVVM.ViewModel.Cards;

namespace DSAMVVM.Core.Formatters
{
    /// <summary>
    /// Formats <see cref="EntraHistoryItemViewModel"/> device records and <see cref="EntraUserHistoryItemViewModel"/>
    /// user profiles for clipboard export.
    /// </summary>
    public static class EntraCardClipboardHelper
    {
        /// <summary>
        /// Builds a structured clipboard summary for an Entra device card.
        /// </summary>
        public static CardClipboardBuilder BuildSummary(EntraHistoryItemViewModel vm)
        {
            var builder = new CardClipboardBuilder();

            if (!vm.IsFound || vm.SelectedDevice == null)
            {
                builder.AddField("Entra Device Search", $"{vm.Query} (Not Found)");
                if (!string.IsNullOrWhiteSpace(vm.ErrorMessage))
                {
                    builder.AddField("Error", vm.ErrorMessage);
                }
                return builder;
            }

            AppendHeader(builder, vm);
            AppendBadges(builder, vm);
            AppendDeviceDetails(builder, vm);
            AppendGroups(builder, vm);

            return builder;
        }

        public static void AppendHeader(CardClipboardBuilder builder, EntraHistoryItemViewModel vm)
        {
            builder.AddHeader(vm.DeviceName, vm.JoinTypeDisplay);
        }

        public static void AppendBadges(CardClipboardBuilder builder, EntraHistoryItemViewModel vm)
        {
            if (vm.IsDisabled)
            {
                builder.AddBadge("Disabled");
            }
            else if (vm.IsEnabled)
            {
                builder.AddBadge("Enabled");
            }

            if (vm.SelectedDevice?.IsManaged == true)
            {
                builder.AddBadge("Managed");
            }

            if (vm.HasDivision)
            {
                builder.AddBadge($"DIV: {vm.DivisionCode}");
            }

            if (vm.HasComputerTypes)
            {
                builder.AddBadge($"Type: {vm.ComputerTypesDisplay}");
            }
        }

        public static void AppendDeviceDetails(CardClipboardBuilder builder, EntraHistoryItemViewModel vm)
        {
            var d = vm.SelectedDevice;
            if (d == null) return;

            builder.AddField("Object ID", d.ObjectId);
            builder.AddField("Device ID", d.DeviceId);
            if (vm.HasDivision)
            {
                builder.AddField("Division", vm.DivisionCode);
            }
            if (vm.HasComputerTypes)
            {
                builder.AddField("Computer Type", vm.ComputerTypesDisplay);
            }
            builder.AddField("Operating System", vm.OperatingSystemDisplay);

            if (vm.HasHardware)
            {
                builder.AddField("Hardware", vm.HardwareDisplay);
            }

            builder.AddField("MDM", vm.MdmDisplayName);
            builder.AddField("Join Type", vm.JoinTypeDisplay);
            builder.AddField("Last Activity", vm.LastActivityDisplay);
            builder.AddField("Registration Date", vm.RegistrationDateDisplay);
            builder.AddField("On-Prem Sync", vm.OnPremSyncDisplay);

            if (d.Owners.Count > 0)
            {
                builder.AddField("Device Owner(s)", string.Join(", ", d.Owners.Select(FormatPerson)));
            }
        }

        public static void AppendGroups(CardClipboardBuilder builder, EntraHistoryItemViewModel vm)
        {
            if (vm.AllGroups.Count == 0) return;

            var items = vm.AllGroups.Select(g =>
            {
                string scope = g.IsDirect ? "Direct" : "Transitive";
                string rule = g.IsDynamic ? "Dynamic" : "Assigned";
                string source = g.IsSyncedFromOnPrem ? "AD Synced" : "Cloud";
                return $"{g.DisplayName} [{scope} | {rule} | {source}]";
            });

            builder.AddList("Entra Groups", items);
        }

        private static string FormatPerson(MVVM.Model.Entra.EntraDeviceOwnerInfo person)
        {
            string identity = !string.IsNullOrWhiteSpace(person.UserPrincipalName)
                ? person.UserPrincipalName
                : person.Mail ?? person.ObjectId;
            return !string.IsNullOrWhiteSpace(person.DisplayName)
                ? $"{person.DisplayName} ({identity})"
                : identity;
        }

        /// <summary>
        /// Builds a complete clipboard dump containing all populated sections and diagnostics for an Entra user card.
        /// </summary>
        public static CardClipboardBuilder BuildUserSummary(EntraUserHistoryItemViewModel vm)
        {
            var builder = new CardClipboardBuilder();

            if (!vm.IsFound || vm.SelectedUser == null)
            {
                builder.AddField("Entra User Search", $"{vm.Query} (Not Found)");
                if (!string.IsNullOrWhiteSpace(vm.ErrorMessage))
                {
                    builder.AddField("Error", vm.ErrorMessage);
                }
                return builder;
            }

            builder.AddHeader(vm.DisplayName, vm.UserPrincipalName);
            foreach (var div in vm.DivisionPills)
            {
                builder.AddBadge($"DIV: {div.Code}");
            }
            builder.AddBadge(vm.IsDisabled ? "Disabled" : "Enabled");
            builder.AddBadge(vm.SyncBadgeText);

            AppendDetailSection(builder, vm.IdentityFields);
            AppendDetailSection(builder, vm.SecurityFields);
            AppendDetailSection(builder, vm.EmploymentFields);
            AppendDetailSection(builder, vm.OnPremFields);

            if (vm.Licenses.Count > 0)
            {
                builder.AddList("Licenses", vm.Licenses.Select(l =>
                    $"{l.SkuPartNumber}: {l.EnabledPlans.Count} enabled" +
                    (l.DisabledPlans.Count > 0 ? $", {l.DisabledPlans.Count} disabled" : string.Empty)));
            }
            else if (!string.IsNullOrWhiteSpace(vm.LicenseLookupError))
            {
                builder.AddField("Licenses Diagnostic", vm.LicenseLookupError);
            }

            if (vm.AssignedPlans.Count > 0)
            {
                builder.AddList("Assigned Service Plans", vm.AssignedPlans);
            }

            if (vm.OwnedDevices.Count > 0)
            {
                builder.AddList("Owned Devices", vm.OwnedDevices.Select(FormatDeviceRef));
            }
            else if (!string.IsNullOrWhiteSpace(vm.OwnedDevicesLookupError))
            {
                builder.AddField("Owned Devices Diagnostic", vm.OwnedDevicesLookupError);
            }

            if (vm.RegisteredDevices.Count > 0)
            {
                builder.AddList("Registered Devices", vm.RegisteredDevices.Select(FormatDeviceRef));
            }
            else if (!string.IsNullOrWhiteSpace(vm.RegisteredDevicesLookupError))
            {
                builder.AddField("Registered Devices Diagnostic", vm.RegisteredDevicesLookupError);
            }

            if (vm.AllGroups.Count > 0)
            {
                var items = vm.AllGroups.Select(g =>
                {
                    string scope = g.IsDirect ? "Direct" : "Transitive";
                    string rule = g.IsDynamic ? "Dynamic" : "Assigned";
                    string source = g.IsSyncedFromOnPrem ? "AD Synced" : "Cloud";
                    return $"{g.DisplayName} [{scope} | {rule} | {source}]";
                });
                builder.AddList("Entra Groups", items);
            }
            else if (!string.IsNullOrWhiteSpace(vm.GroupLookupError))
            {
                builder.AddField("Groups Diagnostic", vm.GroupLookupError);
            }

            return builder;
        }

        private static void AppendDetailSection(CardClipboardBuilder builder, IEnumerable<EntraDetailField> fields)
        {
            foreach (var f in fields)
            {
                builder.AddField(f.Label, f.Value);
            }
        }

        private static string FormatDeviceRef(MVVM.Model.Entra.EntraUserDeviceRef dev)
        {
            string os = string.IsNullOrWhiteSpace(dev.OperatingSystem)
                ? "Unknown OS"
                : $"{dev.OperatingSystem} {dev.OperatingSystemVersion}".Trim();
            string managed = dev.IsManaged == true ? "Managed" : "Unmanaged";
            return $"{dev.DisplayName} [{os} | {dev.JoinTypeDisplay} | {managed}]";
        }
    }
}
