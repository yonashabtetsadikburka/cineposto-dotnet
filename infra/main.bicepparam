// The parameters of main.bicep. Nothing here is secret: the secrets are put in the vault by hand.
// The values that change from one run to the next come from environment variables (see infra/README.md).
using './main.bicep'

param stage = readEnvironmentVariable('CINEPOSTO_STAGE', 'vault')
param domain = 'cineposto.burkasolutions.dev'
param adminPrincipalId = readEnvironmentVariable('CINEPOSTO_ADMIN_PRINCIPAL_ID', '')
param imageOwner = 'yonashabtetsadikburka'
param imageTag = readEnvironmentVariable('CINEPOSTO_IMAGE_TAG', 'main')
// 04:00 UTC: 05:00 in Rome in winter, 06:00 in summer.
param scraperSchedule = '0 4 * * *'
param scraperCinemas = readEnvironmentVariable('CINEPOSTO_SCRAPER_CINEMAS', '')
