DESTDIR=
DOTNET_FRAMEWORK=net11.0
APP_PROJECT_NAMES=Org Blogs Api
SLNDIR=..
APP_INSTALL_ENV=preprod
APP_INSTALL_PREFIX=preprod-
CRAFTSMANDIR=/srv/www/craftsman

include .$(APP_INSTALL_ENV).env

service_subdir = $(if $(filter Org,$1),org,$(if $(filter Blogs,$1),blogs,$(if $(filter Api,$1),api,$1)))

reinstall: copy-binaries
	@$(MAKE) install-services
	@for project in $(APP_PROJECT_NAMES); do \
		echo "🚀 Starting $(APP_INSTALL_PREFIX)yavsc$${project}" ; \
		sudo systemctl start $(APP_INSTALL_PREFIX)yavsc$${project} ; done
	@echo "💯 backend started"

reinstall-prod:
	make reinstall APP_INSTALL_PREFIX= APP_INSTALL_ENV=production

generated/$(APP_INSTALL_PREFIX)yavscOrg.service:
generated/$(APP_INSTALL_PREFIX)yavscBlogs.service:
generated/$(APP_INSTALL_PREFIX)yavscApi.service:

generated/$(APP_INSTALL_PREFIX)yavsc%.service: generated/ template.service Makefile .$(APP_INSTALL_ENV).env
	@cat template.service | APP_NAME="$*" \
	DESTDIR="$(DESTDIR)" \
	HTTP_HOST="$(HTTP_HOST)" \
	HTTP_PORT="$($*_PORT)" \
	APPDIR="$(APPDIR)/$(call service_subdir,$*)" \
	APP_BASEDIR="$(APPDIR)" \
	APP_SYSLOG_ID="$(APP_INSTALL_PREFIX)yavsc$*" \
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

generate-service-units: generated/$(APP_INSTALL_PREFIX)yavscOrg.service generated/$(APP_INSTALL_PREFIX)yavscBlogs.service generated/$(APP_INSTALL_PREFIX)yavscApi.service

# --- Vhosts nginx (générés par envsubst, à l'image des unités systemd) ---
#   make generate-nginx                                      -> generated/nginx/preprod-yavsc{Org,Blogs,Api}
#   make generate-nginx APP_INSTALL_ENV=production APP_INSTALL_PREFIX= -> prod (yavsc/api/blogs.pschneider.fr)
#
# HTTP/3 (QUIC) termine au edge nginx (plan contrib/quic.md). Requiert nginx
# avec http_v3_module + UDP 443 ouvert. reuseport sur Org uniquement
# (QUIC_OPTS). Les vhosts générés vont dans generated/nginx/ (gitignoré).
NGINX_TEMPLATE := template.vhost
NGINX_OUT_DIR  := generated/nginx
NGINX_HOSTS    := Org Blogs Api
DOMAIN_ROOT    ?= pschneider.fr
# Schéma backend Kestrel : https en prod (Kestrel écoute HTTPS, cert Let's
# Encrypt), http en preprod (Kestrel écoute HTTP simple, cf. .preprod.env).
BACKEND_SCHEME ?= $(if $(filter production,$(APP_INSTALL_ENV)),https,http)
# sous-domaine par hôte : Org -> yavsc, Api -> api, Blogs -> blogs
nginx_subdomain = $(if $(filter Org,$1),yavsc,$(if $(filter Api,$1),api,$(if $(filter Blogs,$1),blogs,$1)))
# domaine complet : <prefix><subdomain>.<DOMAIN_ROOT>
#   prod    Org -> yavsc.pschneider.fr
#   preprod Org -> preprod-yavsc.pschneider.fr
nginx_domain = $(APP_INSTALL_PREFIX)$(call nginx_subdomain,$1).$(DOMAIN_ROOT)

# QUIC_OPTS : "reuseport" n'est légal qu'une seule fois par addr:port
# (443/udp). preprod et prod partagent aujourd'hui la même IP, donc on ne
# l'active qu'en production, sur Org uniquement. En preprod, QUIC_OPTS est
# vide sur tous les vhosts (sinon nginx refuse la config : duplicate
# reuseport sur le même socket 443/udp entre preprod-Org et prod-Org).
$(NGINX_OUT_DIR)/$(APP_INSTALL_PREFIX)yavsc%: $(NGINX_OUT_DIR) $(NGINX_TEMPLATE) .$(APP_INSTALL_ENV).env
	@cat $(NGINX_TEMPLATE) \
	  | DOMAIN="$(call nginx_domain,$*)" \
	    BACKEND_SCHEME="$(BACKEND_SCHEME)" \
	    HTTP_HOST="$(HTTP_HOST)" \
	    BACKEND_PORT="$($*_PORT)" \
	    QUIC_OPTS="$(if $(filter production,$(APP_INSTALL_ENV)),$(if $(filter Org,$*), reuseport,),)" \
	  envsubst '$$DOMAIN $$BACKEND_SCHEME $$HTTP_HOST $$BACKEND_PORT $$QUIC_OPTS' > $@
	@echo Created nginx vhost: $@

generate-nginx: $(addprefix $(NGINX_OUT_DIR)/$(APP_INSTALL_PREFIX)yavsc,$(NGINX_HOSTS))

generate-nginx-prod:
	make generate-nginx APP_INSTALL_ENV=production APP_INSTALL_PREFIX=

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
# Les templates actuels sont issus de la preprod (préfixe preprod-, ports
# 88-93) ; pour la prod il faudra un template prod (ports 82-87, sans préfixe).
export ASPNETCORE_Smtp__Password
APPSETTINGS_OUT_DIR := generated/appsettings
APPSETTINGS_HOSTS   := org api blogs

$(APPSETTINGS_OUT_DIR)/appsettings-%.json: $(APPSETTINGS_OUT_DIR) template.appsettings-%.json .$(APP_INSTALL_ENV).env
	@jq --arg domain "$(DOMAIN_ROOT)" \
	    'walk(if type=="string" then gsub("\\$$DOMAIN"; $$domain) else . end) | if has("Smtp") then .Smtp.Password = env["ASPNETCORE_Smtp__Password"] else . end' \
	    template.appsettings-$*.json > $@
	@echo Created appsettings: $@

generate-appsettings: $(addprefix $(APPSETTINGS_OUT_DIR)/appsettings-,$(addsuffix .json,$(APPSETTINGS_HOSTS)))

$(APPSETTINGS_OUT_DIR):
	@mkdir -p $@

install-service-%: /etc/systemd/system/$(APP_INSTALL_PREFIX)yavsc%.service
	sudo systemctl daemon-reload
	sudo systemctl enable $(APP_INSTALL_PREFIX)yavsc$*

install-services: install-service-Org install-service-Blogs install-service-Api

copy-binaries: build_publish_Org build_publish_Blogs build_publish_Api buildCraftsman stop-services
	@for project in $(APP_PROJECT_NAMES); \
		do LCAPI=$$(echo $${project}|tr [:upper:] [:lower:]) ; \
		echo "$${project} -> $${LCAPI}" ; \
		BINDIR="$(SLNDIR)/src/Yavsc.$${project}/bin/$(CONFIGURATION)/$(DOTNET_FRAMEWORK)/publish" ; \
		APP_SERVICE_DIR="$(DESTDIR)$(APPDIR)/$${LCAPI}" ; \
		echo BINDIR: $${BINDIR} ; \
		rm -f $${BINDIR}/appsettings-$${LCAPI}-dist.json ; \
		mv -f $${BINDIR}/appsettings-$${LCAPI}.json \
		   $${BINDIR}/appsettings-$${LCAPI}-dist.json ; \
		rm -f $${BINDIR}/appsettings-$${LCAPI}.json ; \
		sync ; \
		ls $${BINDIR}/appsettings* 2>&1 ; \
		sudo install -d "$${APP_SERVICE_DIR}" ; \
		if sudo test -f "$(DESTDIR)$(APPDIR)/appsettings-$${LCAPI}.json" \
			&& ! sudo test -e "$${APP_SERVICE_DIR}/appsettings-$${LCAPI}.json"; then \
			sudo cp -a "$(DESTDIR)$(APPDIR)/appsettings-$${LCAPI}.json" "$${APP_SERVICE_DIR}/" ; \
		fi ; \
		sudo cp -a $${BINDIR}/. "$${APP_SERVICE_DIR}" ; \
	done
	@sudo chown -R $(USER_AND_GROUP) \
		$(DESTDIR)$(APPDIR)/org \
		$(DESTDIR)$(APPDIR)/blogs \
		$(DESTDIR)$(APPDIR)/api
	@sync
	
	BINDIR="$(SLNDIR)/src/PostIt/PostIt.Browser/bin/$(CONFIGURATION)/$(DOTNET_FRAMEWORK)-browser/publish" ; \
	echo BINDIR: $${BINDIR} ; \
	sudo cp -a $${BINDIR}/* $(CRAFTSMANDIR) ; \
	sudo chown -R $(USER_AND_GROUP) $(CRAFTSMANDIR)

$(DESTDIR)/etc/systemd/system/$(APP_INSTALL_PREFIX)yavsc%.service:  generated/$(APP_INSTALL_PREFIX)yavsc%.service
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
	  echo "🖒 enable $(APP_INSTALL_PREFIX)yavsc$${project}" ; \
		sudo systemctl enable $(APP_INSTALL_PREFIX)yavsc$${project} ; \
	  echo "🚀 start $(APP_INSTALL_PREFIX)yavsc$${project}" ; \
		sudo systemctl start $(APP_INSTALL_PREFIX)yavsc$${project} ; \
	done

stop-services:
	@for project in $(APP_PROJECT_NAMES); \
	do \
	  echo "🔥 Stopping $(APP_INSTALL_PREFIX)yavsc$${project}" ; \
		sudo systemctl stop $(APP_INSTALL_PREFIX)yavsc$${project} ; \
	done

$(SLNDIR)/src/Yavsc.Org/bin/$(CONFIGURATION)/$(DOTNET_FRAMEWORK)/publish: build_publish
$(SLNDIR)/src/Yavsc.Blogs/bin/$(CONFIGURATION)/$(DOTNET_FRAMEWORK)/publish: build_publish
$(SLNDIR)/src/Yavsc.Api/bin/$(CONFIGURATION)/$(DOTNET_FRAMEWORK)/publish: build_publish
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
