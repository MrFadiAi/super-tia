using Siemens.Engineering;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>
/// Read-only security reader: the project users, roles and anonymous-user presence via the Umac
/// configurator (V17+; V16 has no Umac and refuses honestly). Reflection only - the Umac types
/// do not exist in the V16 API assembly, so no typed access compiles across all three variants.
/// Names and structure only - passwords are never read, set, or echoed.
/// </summary>
public static class ProjectUserReader
{
    private const string UmacType = "Siemens.Engineering.Umac.UmacConfigurator, Siemens.Engineering";

    public static object Read(Project project, int? tiaVersion)
    {
        var refusal = ProtectionReportDecoder.ProjectUsersRefusal(tiaVersion);
        if (refusal is not null)
        {
            return new
            {
                @refused = true,
                reason = refusal,
            };
        }

        var users = new List<object>();
        var systemRoles = new List<object>();
        var customRoles = new List<object>();
        string? anonymous = null;
        string? error = null;

        try
        {
            var configurator = GetServiceByReflection(project, UmacType);
            if (configurator is null)
            {
                return new
                {
                    @refused = true,
                    reason = "the Umac configurator service is not available on this project (the project may predate user management).",
                };
            }

            foreach (var user in Enumerate(configurator, "ProjectUsers"))
            {
                var roles = new List<string>();
                foreach (var role in Enumerate(Prop(node: user, "Roles") ?? Prop(node: user, "RoleAssociation"), "Role"))
                {
                    roles.Add(Prop(node: role, "Name") as string ?? "");
                }

                users.Add(new
                {
                    name = Prop(node: user, "Name") as string ?? "",
                    isActive = Prop(node: user, "IsActive"),
                    authType = Prop(node: user, "ProjectUserAuthenticationType")?.ToString(),
                    roles,
                });
            }

            foreach (var role in Enumerate(configurator, "SystemRoles"))
            {
                systemRoles.Add(new
                {
                    name = Prop(node: role, "Name") as string ?? "",
                    identifier = Prop(node: role, "Identifier")?.ToString(),
                });
            }

            foreach (var role in Enumerate(configurator, "CustomRoles"))
            {
                customRoles.Add(new
                {
                    name = Prop(node: role, "Name") as string ?? "",
                    identifier = Prop(node: role, "Identifier")?.ToString(),
                });
            }

            var anonymousUser = Prop(node: configurator, "AnonymousUser");
            anonymous = anonymousUser is null ? null : "present";
        }
        catch (Exception ex) when (ex is EngineeringException or System.Reflection.TargetException or global::System.MissingMethodException)
        {
            error = $"unavailable: {ex.Message}";
        }

        return new
        {
            @refused = false,
            users,
            systemRoles,
            customRoles,
            anonymous,
            error,
            note = "User names and roles are reported; passwords are never read. Files holding plaintext credentials in or near the project folder are outside TIA protection - review them separately.",
        };
    }

    private static object? GetServiceByReflection(IEngineeringServiceProvider provider, string typeName)
    {
        var type = Type.GetType(typeName, throwOnError: false)
            ?? typeof(IEngineeringServiceProvider).Assembly.GetType(typeName);
        if (type is null)
        {
            return null;
        }

        var method = typeof(IEngineeringServiceProvider)
            .GetMethod("GetService")
            .MakeGenericMethod(type);
        return method.Invoke(provider, null);
    }

    private static System.Collections.IEnumerable Enumerate(object owner, string property)
    {
        var value = Prop(node: owner, property);
        if (value is null)
        {
            return System.Linq.Enumerable.Empty<object>();
        }

        if (value is System.Collections.IEnumerable enumerable and not string)
        {
            return enumerable.Cast<object>();
        }

        return System.Linq.Enumerable.Empty<object>();
    }

    private static object? Prop(object node, string property)
    {
        try
        {
            return node.GetType().GetProperty(property)?.GetValue(node);
        }
        catch (System.Reflection.TargetException)
        {
            return null;
        }
        catch (System.Reflection.AmbiguousMatchException)
        {
            return null;
        }
    }
}
