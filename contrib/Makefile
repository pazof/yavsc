DESTDIR=
DOTNET_FRAMEWORK=net11.0
SFU_ENABLED ?= false
CRAFTSMANDIR=/srv/www/craftsman
SLNDIR=..

include .production.env
export SFU_SHARED_SECRET
export SFU_ALLOWED_ORIGIN
export Sfu_PORT
export SFU_SERVICE_URL

DEPLOY_APP_DIRS=$(DESTDIR)$(APPDIR)/org $(DESTDIR)$(APPDIR)/blogs $(DESTDIR)$(APPDIR)/api $(if $(filter true,$(SFU_ENABLED)),$(DESTDIR)$(APPDIR)/sfu)
SFU_PROJECTS = $(if $(filter true,$(SFU_ENABLED)),Sfu)
APP_PROJECT_NAMES=Org Blogs Api $(SFU_PROJECTS)

service_subdir = $(if $(filter Org,$1),org,$(if $(filter Blogs,$1),blogs,$(if $(filter Api,$1),api,$1)))

reinstall: copy-binaries
	@$(MAKE) install-services
	@for project in $(APP_PROJECT_NAMES); do \
		echo "🚀 Starting yavsc$${project}" ; \
		sudo systemctl start yavsc$${project} ; done
	@echo "💯 backend started"

generated/yavscOrg.service:
generated/yavscBlogs.service:
generated/yavscApi.service:
generated/yavscSfu.service:

check-sfu-config:
	@test -n "$$Sfu_PORT" || (echo "Sfu_PORT is required when SFU_ENABLED=true" >&2; exit 1)
	@test -n "$$SFU_SERVICE_URL" || (echo "SFU_SERVICE_URL is required when SFU_ENABLED=true" >&2; exit 1)
	@test -n "$$SFU_ALLOWED_ORIGIN" || (echo "SFU_ALLOWED_ORIGIN is required when SFU_ENABLED=true" >&2; exit 1)
	@test $${#SFU_SHARED_SECRET} -ge 32 || \
		(echo "SFU_SHARED_SECRET must contain at least 32 characters" >&2; exit 1)

generated/yavscSfu.service: generated/ template.sfu.service Makefile .production.env
	$(MAKE) check-sfu-config
	@cat template.sfu.service | APP_NAME="Sfu" \
	DESTDIR="$(DESTDIR)" \
	HTTP_HOST="$(HTTP_HOST)" \
	HTTP_PORT="$(Sfu_PORT)" \
	APPDIR="$(APPDIR)/sfu" \
	APP_BASEDIR="$(APPDIR)" \
	APP_SYSLOG_ID="yavscSfu" \
	ENV="production" \
	envsubst > $@
	@echo Created service file: $@

generated/yavsc%.service: generated/ template.service Makefile .production.env
	@AUDIO_VIDEO_CALLS_ENABLED=false; \
	AUDIO_VIDEO_CALLS_SFU_URL=; \
	AUDIO_VIDEO_CALLS_SFU_SECRET=; \
	if [ "$*" = "Api" ]; then \
		AUDIO_VIDEO_CALLS_ENABLED="$(SFU_ENABLED)"; \
		AUDIO_VIDEO_CALLS_SFU_URL="$(SFU_SERVICE_URL)"; \
		AUDIO_VIDEO_CALLS_SFU_SECRET="$$SFU_SHARED_SECRET"; \
	fi; \
	export AUDIO_VIDEO_CALLS_ENABLED AUDIO_VIDEO_CALLS_SFU_URL AUDIO_VIDEO_CALLS_SFU_SECRET; \
	cat template.service | APP_NAME="$*" \
	DESTDIR="$(DESTDIR)" \
	HTTP_HOST="$(HTTP_HOST)" \
	HTTP_PORT="$($*_PORT)" \
	APPDIR="$(APPDIR)/$(call service_subdir,$*)" \
	APP_BASEDIR="$(APPDIR)" \
	APP_SYSLOG_ID="yavsc$*" \
	POSTGRES_HOST="$(POSTGRES_HOST)" \
	POSTGRES_PORT="$(POSTGRES_PORT)" \
	POSTGRES_DB="$(POSTGRES_DB)" \
	POSTGRES_USER="$(POSTGRES_USER)" \
	POSTGRES_PASSWORD="$(POSTGRES_PASSWORD)" \
	ANTHROPIC_API_KEY="$(ANTHROPIC_API_KEY)" \
	ANTHROPIC_MAX_TOKENS="$(ANTHROPIC_MAX_TOKENS)" \
	ASPNETCORE_Smtp__Host="$(ASPNETCORE_Smtp__Host)" \
	ASPNETCORE_Smtp__Port="$(ASPNETCORE_Smtp__Port)" \
	ASPNETCORE_Smtp__SenderName=$(ASPNETCORE_Smtp__SenderName) \
	ASPNETCORE_Smtp__SenderEmail="$(ASPNETCORE_Smtp__SenderEmail)" \
	ASPNETCORE_Smtp__UserName="$(ASPNETCORE_Smtp__UserName)" \
	ASPNETCORE_Smtp__Password="$(ASPNETCORE_Smtp__Password)" \
	envsubst > $@
	@echo Created service file: $@

generate-service-units: generated/yavscOrg.service generated/yavscBlogs.service generated/yavscApi.service $(addprefix generated/yavsc,$(addsuffix .service,$(SFU_PROJECTS)))

# --- Vhosts nginx (générés par envsubst, à l'image des unités systemd) ---
#   make generate-nginx -> generated/nginx/yavsc{Org,Blogs,Api,Sfu}
#
# HTTP/3 (QUIC) termine au edge nginx (plan contrib/quic.md). Requiert nginx
# avec http_v3_module + UDP 443 ouvert. reuseport sur Org uniquement
# (QUIC_OPTS). Les vhosts générés vont dans generated/nginx/ (gitignoré).
NGINX_TEMPLATE := template.vhost
NGINX_OUT_DIR  := generated/nginx
NGINX_HOSTS    := Org Blogs Api $(SFU_PROJECTS)
DOMAIN_ROOT    ?= pschneider.fr
# Les applications Org, Blogs et Api sont servies par Kestrel en HTTPS.
BACKEND_SCHEME ?= https
# sous-domaine par hôte : Org -> yavsc, Api -> api, Blogs -> blogs
nginx_subdomain = $(if $(filter Org,$1),yavsc,$(if $(filter Api,$1),api,$(if $(filter Blogs,$1),blogs,$(if $(filter Sfu,$1),sfu,$1))))
nginx_backend_scheme = $(if $(filter Sfu,$1),http,$(BACKEND_SCHEME))
# domaine complet : <subdomain>.<DOMAIN_ROOT>
#   Org -> yavsc.pschneider.fr
nginx_domain = $(call nginx_subdomain,$1).$(DOMAIN_ROOT)

# QUIC_OPTS : "reuseport" n'est légal qu'une seule fois par addr:port
# (443/udp), donc il est activé uniquement sur Org.
$(NGINX_OUT_DIR)/yavsc%: $(NGINX_OUT_DIR) $(NGINX_TEMPLATE) .production.env
	@cat $(NGINX_TEMPLATE) \
	  | DOMAIN="$(call nginx_domain,$*)" \
	    BACKEND_SCHEME="$(call nginx_backend_scheme,$*)" \
	    HTTP_HOST="$(HTTP_HOST)" \
	    BACKEND_PORT="$($*_PORT)" \
	    QUIC_OPTS="$(if $(filter Org,$*), reuseport,)" \
	  envsubst '$$DOMAIN $$BACKEND_SCHEME $$HTTP_HOST $$BACKEND_PORT $$QUIC_OPTS' > $@
	@echo Created nginx vhost: $@

generate-nginx: $(addprefix $(NGINX_OUT_DIR)/yavsc,$(NGINX_HOSTS))

generate-nginx-prod:
	$(MAKE) generate-nginx



$(NGINX_OUT_DIR):
	@mkdir -p $@

# --- appsettings (générés depuis template.appsettings-*.json) ---
#   make generate-appsettings -> generated/appsettings/appsettings-{org,api,blogs}.json
#
# Substitue $DOMAIN (racine du domaine, cf. DOMAIN_ROOT) dans toutes les
# chaînes, et $SMTP_PASSWORD (secret du .env) dans Smtp.Password.
# On utilise jq (et non envsubst) car envsubst n'échappe pas le JSON : un
# secret contenant \ ou " casserait le JSON (le mot de passe SMTP actuel
# contient un \). jq lit le secret depuis l'environnement (export) ->
# échappement JSON correct, aucun shell-quoting ni exposition en ligne de cmd.
export ASPNETCORE_Smtp__Password
APPSETTINGS_OUT_DIR := generated/appsettings
APPSETTINGS_HOSTS   := org api blogs

$(APPSETTINGS_OUT_DIR)/appsettings-%.json: $(APPSETTINGS_OUT_DIR) template.appsettings-%.json .production.env
	@jq --arg domain "$(DOMAIN_ROOT)" \
	    'walk(if type=="string" then gsub("\\$$DOMAIN"; $$domain) else . end) | if has("Smtp") then .Smtp.Password = env["ASPNETCORE_Smtp__Password"] else . end' \
	    template.appsettings-$*.json > $@
	@echo Created appsettings: $@

generate-appsettings: $(addprefix $(APPSETTINGS_OUT_DIR)/appsettings-,$(addsuffix .json,$(APPSETTINGS_HOSTS)))

$(APPSETTINGS_OUT_DIR):
	@mkdir -p $@

install-service-%: /etc/systemd/system/yavsc%.service
	sudo systemctl daemon-reload
	sudo systemctl enable yavsc$*

install-services: install-service-Org install-service-Blogs install-service-Api $(addprefix install-service-,$(SFU_PROJECTS))

copy-binaries: build_publish_Org build_publish_Blogs build_publish_Api $(addprefix build_publish_,$(SFU_PROJECTS)) buildCraftsman stop-services
	@for project in $(APP_PROJECT_NAMES); \
		do LCAPI=$$(echo $${project}|tr [:upper:] [:lower:]) ; \
		echo "$${project} -> $${LCAPI}" ; \
		BINDIR="$(SLNDIR)/src/Yavsc.$${project}/bin/$(CONFIGURATION)/$(DOTNET_FRAMEWORK)/publish" ; \
		APP_SERVICE_DIR="$(DESTDIR)$(APPDIR)/$${LCAPI}" ; \
		echo BINDIR: $${BINDIR} ; \
		if [ "$${project}" != "Sfu" ]; then \
			rm -f $${BINDIR}/appsettings-$${LCAPI}-dist.json ; \
			mv -f $${BINDIR}/appsettings-$${LCAPI}.json \
			   $${BINDIR}/appsettings-$${LCAPI}-dist.json ; \
			rm -f $${BINDIR}/appsettings-$${LCAPI}.json ; \
			ls $${BINDIR}/appsettings* 2>&1 ; \
		fi ; \
		sync ; \
		sudo install -d "$${APP_SERVICE_DIR}" ; \
		if [ "$${project}" != "Sfu" ] && sudo test -f "$(DESTDIR)$(APPDIR)/appsettings-$${LCAPI}.json" \
			&& ! sudo test -e "$${APP_SERVICE_DIR}/appsettings-$${LCAPI}.json"; then \
			sudo cp -a "$(DESTDIR)$(APPDIR)/appsettings-$${LCAPI}.json" "$${APP_SERVICE_DIR}/" ; \
		fi ; \
		sudo cp -a $${BINDIR}/. "$${APP_SERVICE_DIR}" ; \
	done
	@sudo chown -R $(USER_AND_GROUP) $(DEPLOY_APP_DIRS)
	@sync
	
	BINDIR="$(SLNDIR)/src/PostIt/PostIt.Browser/bin/$(CONFIGURATION)/$(DOTNET_FRAMEWORK)-browser/publish" ; \
	echo BINDIR: $${BINDIR} ; \
	sudo cp -a $${BINDIR}/* $(CRAFTSMANDIR) ; \
	sudo chown -R $(USER_AND_GROUP) $(CRAFTSMANDIR)

$(DESTDIR)/etc/systemd/system/yavsc%.service: generated/yavsc%.service
	sudo cp $^ $@
	sudo chown root:root $@

buildCraftsman: 
	dotnet publish $(SLNDIR)/src/PostIt/PostIt.Browser/PostIt.Browser.csproj

build_publish_%: clean_publish_dir_%
	@ASPNETCORE_ENV=$(CONFIGURATION) dotnet publish $(SLNDIR)/src/Yavsc.$*/Yavsc.$*.csproj

clean_publish_dir_%:
	@rm -rf $(SLNDIR)/src/Yavsc.$*/bin/$(CONFIGURATION)/$(DOTNET_FRAMEWORK)/publish

install: copy-binaries
	@$(MAKE) install-services
	@sudo systemctl daemon-reload
	@for project in $(APP_PROJECT_NAMES); \
	do \
	  echo "🖒 enable yavsc$${project}" ; \
		sudo systemctl enable yavsc$${project} ; \
	  echo "🚀 start yavsc$${project}" ; \
		sudo systemctl start yavsc$${project} ; \
	done

stop-services:
	@for project in $(APP_PROJECT_NAMES); \
	do \
	  echo "🔥 Stopping yavsc$${project}" ; \
		sudo systemctl stop yavsc$${project} ; \
	done

$(SLNDIR)/src/Yavsc.Org/bin/$(CONFIGURATION)/$(DOTNET_FRAMEWORK)/publish: build_publish
$(SLNDIR)/src/Yavsc.Blogs/bin/$(CONFIGURATION)/$(DOTNET_FRAMEWORK)/publish: build_publish
$(SLNDIR)/src/Yavsc.Api/bin/$(CONFIGURATION)/$(DOTNET_FRAMEWORK)/publish: build_publish
$(SLNDIR)/src/Yavsc.Sfu/bin/$(CONFIGURATION)/$(DOTNET_FRAMEWORK)/publish: build_publish
$(SLNDIR)/src/PostIt/PostIt.Browser/bin/$(CONFIGURATION)/$(DOTNET_FRAMEWORK)/publish: build_publish

showConfig:
	@echo CONFIGURATION: $(CONFIGURATION)
	@echo APPDIR: $(APPDIR)

showApiLogs:
	@sudo journalctl -u yavscApi.service -S "2 min ago" | tee yavscApi.log

showOrgLogs:
	@sudo journalctl -u yavscOrg.service -S "2 min ago" | tee yavscOrg.log

showBlogsLogs:
	@sudo journalctl -u yavscBlogs.service -S "2 min ago" | tee yavscBlogs.log

clean:
	@rm -rf generated

generated/:
	@mkdir -p $@
