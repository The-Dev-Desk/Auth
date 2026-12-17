# Identity Platform

Identity is an open-source, application-level identity and organization-management
foundation for developers building their own applications. It integrates with
Auth0 for hosted authentication; it is not an identity provider or a replacement
for Auth0. The project includes a .NET API and React account portal, with
configuration for Azure deployments.

It supports registration and sign-in, email verification, organizations,
invitations, memberships, and API integration. Some workflows are optional or
disabled by default; review the linked guides for configuration and limitations.
Identity is pre-release and is not ready for real users or data. See
[production readiness](production-readiness.md) before planning a deployment.

- [Local development](local-development.md): configure and run the project.
- [Auth0 setup](auth0.md): configure authentication and identity workflows.
- [Invitations](invitations.md): configure invitation delivery.
- [API usage](api.md): call the API.
- [Operations and deployment](operations.md): deploy and operate the project.
- [Production readiness](production-readiness.md): review release gates.
- [Contributing](contributing.md): work on the codebase.

The [repository](https://github.com/The-Dev-Desk/Identity) also contains the
[architecture](https://github.com/The-Dev-Desk/Identity/blob/main/ARCHITECTURE.md),
[frontend](https://github.com/The-Dev-Desk/Identity/blob/main/web/README.md),
and [Terraform](https://github.com/The-Dev-Desk/Identity/blob/main/infra/terraform/README.md)
guides.
