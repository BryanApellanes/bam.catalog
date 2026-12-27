# bam.catalog

The catalog of what we offer (applications, products, SKUs, bundles and our own domains), the rules that keep it sound, and the host names it builds. It's story 1 of the onboarding model, [threeheadz-tracker#94](https://github.com/BryanApellanes/threeheadz-tracker/issues/94), built under [bamtk#515](https://github.com/BryanApellanes/bamtk/issues/515) and wired into bamtk under [bamtk#516](https://github.com/BryanApellanes/bamtk/issues/516).

The library depends only on .NET. Its tests use bam.test.

## The model

| Entry | What it is | Links |
|---|---|---|
| `ApplicationEntry` | Software we build once and every customer shares, named for what it does (Logger), and `customerAddresses`: how its customers are addressed | — |
| `ProductEntry` | The named offer a customer subscribes to (Lumberjack) | `applications`: one or more application handles |
| `SkuEntry` | One purchasable size: `quantity`, `unit` and `interval` (`once`, `month` or `year`) | `product` |
| `BundleEntry` | A named set of SKUs sold together | `skus` |
| `DomainEntry` | One of our domains, every `roles` entry it plays, its `mainRole`, `status`, the `pages` under it, optionally the `organization` and `brand` it's known by, and `customerHosts` when customers of its application get named hosts under it | optional `product`, `application` |

### Customer addresses

How each application addresses its customers is a catalog fact, `customerAddresses` (threeheadz-tracker#94, revision 13):

| Value | Meaning | Example |
|---|---|---|
| `named-host` | Customers get `{name}.{domain}` on the one live domain of this application marked `customerHosts: true` | `identity` on whoiam.is: contoso.whoiam.is |
| `application` | The application gives its customers their addresses itself | `digital-operations` (the platform's `sites.threeheadz.com`) |
| `product-host` | Customers use the product's own host; no host carries their name unless they bring their own domain | `logger` on lumberjack.live |

Left out, an application reads as `product-host` (`CustomerAddressKinds.Of`), the value that puts no customer's name in a host. Onboarding reads it: a `named-host` application gets a host per listed name, and the others get a stated "no host here" line, never a refusal.

Roles are `organization`, `brand`, `application`, `product`, `feature`, `store`, `showcase` and `unused`. Statuses are `live`, `parked`, `reserved` and `unused`. Who our customers are (organizations, brands, branding, customer hosts) never goes in the catalog; that lives in a database.

## catalog.json

```json
{
  "applications": [ { "handle": "logger", "name": "Logger", "customerAddresses": "product-host" } ],
  "products": [ { "handle": "lumberjack", "name": "Lumberjack", "applications": [ "logger" ] } ],
  "skus": [ { "handle": "lumberjack-1gb-workstation", "name": "1GB per workstation", "product": "lumberjack", "quantity": 1, "unit": "GB per workstation", "interval": "month" } ],
  "bundles": [ { "handle": "essential", "name": "Essential", "skus": [ "lumberjack-1gb-workstation" ] } ],
  "domains": [ { "name": "lumberjack.live", "roles": [ "product" ], "mainRole": "product", "status": "live", "product": "lumberjack" } ]
}
```

`FileCatalogSource` reads it and throws `CatalogException` listing every problem, so a host with a broken catalog doesn't start. It refuses a field it doesn't know and a key given twice (in any case), so neither a misspelling nor a repeat can quietly drop a value; a null list, entry or value is a rule finding, so a loaded catalog holds none. Comments and trailing commas are allowed; the file can be at most 1 MiB.

## The rules

`CatalogRules.Check` returns one `CatalogFinding` per problem:
- **Handles:** every handle is a `HostLabel` and appears once in its kind.
- **Links:** every product, SKU, bundle and domain link names an entry that exists.
- **Reserved names:** no application takes one of our own names or a domain's page.
- **Nulls:** a null list, entry or list value is reported.
- **Customer addresses:** `customerAddresses` is one of `named-host`, `application` or `product-host`; a `named-host` application has exactly one live domain marked `customerHosts` that names it; a `customerHosts` domain names an application, and that application is `named-host`.
- **Values:** names are present; a SKU's quantity is more than zero, with a unit and a known interval; a domain is a lower-case domain name with known roles, a main role among them, a known status and well-formed, unrepeated pages.

`CatalogRules.ReservedNames` is the list onboarding checks a new organization's name against: our own names, every application handle and every page.

## Host names

`HostLabel` is one part of a host name: 1 to 63 lower-case letters, digits and hyphens, with no hyphen at either end and no `--` in the third and fourth places (the `xn--` slot that can hide look-alike letters). `IsReserved` covers the levels, our own hosts, mail names and names that would mislead someone signing in or paying (`HostLabel.ReservedNames`). `IsReservedForOrganizations` adds `id` and `identity` (`HostLabel.OrganizationReservedNames`): fine for an application on a customer's own domain (`id.starbucks.com`), never for an organization on ours. `CatalogRules.ReservedNames` includes both lists.

`HostNames` builds the three shapes, with the organization or application first and then the level:

| Shape | dev | test | prod |
|---|---|---|---|
| `ForProduct("whoiam.is", level)` | `dev.whoiam.is` | `test.whoiam.is` | `www.whoiam.is` |
| `ForOrganization(starbucks, "whoiam.is", level)` | `starbucks.dev.whoiam.is` | `starbucks.test.whoiam.is` | `starbucks.whoiam.is` |
| `ForCustomerDomain(identity, "starbucks.com", level)` | `identity.dev.starbucks.com` | `identity.test.starbucks.com` | `identity.starbucks.com` |

A reserved label (for `ForOrganization`, one reserved for organizations), `default(HostLabel)`, a domain that isn't lower case, or a host over 253 characters throws `ArgumentException`. A host name picks branding and suggests an organization; it never proves who may enter.

## Tests

`bam.catalog.tests` runs with bam.test: `dotnet run --project bam.catalog.tests -- --ut`, from a checkout where bam.test and bam.console sit beside this repo (bamtk's `submodules/` layout). CI rebuilds that layout with bamtk's `framework-test` workflow.
