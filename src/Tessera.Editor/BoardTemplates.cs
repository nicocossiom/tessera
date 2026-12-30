using Avalonia;
using Tessera.Canvas;

namespace Tessera.Editor;

public partial class BoardWindow
{
    public record DiagramTemplate(string Group, string Icon, string Title, string Hint,
        (int X, int Y, string Shape, string Name, string Color)[] Nodes,
        (int From, int To, string? Label)[] Links);

    public static List<DiagramTemplate> Templates()
    {
        var list = new List<DiagramTemplate>();
        string diagrams = T("Diagrams","Diagramas"), infrastructure = T("Architecture","Arquitectura"),
            data = T("Data models","Modelos de datos"), uml = T("UML & software","UML y software");
        void Diagram(string group, string icon, string title, string hint,
            (int X, int Y, string Shape, string Name, string Color)[] nodes, params (int, int, string?)[] edges)
            => list.Add(new(group, icon, title, hint, nodes, edges));
        Diagram(diagrams,"flow",T("Flowchart","Diagrama de flujo"),T("Start, process and end","Inicio, proceso y fin"),
            [(0,0,"ellipse",T("Start","Inicio"),"4"), (2,0,"rectangle",T("Process","Proceso"),"5"), (4,0,"ellipse",T("End","Fin"),"6")],
            (0,1,null),(1,2,null));
        Diagram(diagrams, "data", T("Data flow", "Flujo de datos"), T("Trace inputs to two destinations", "Del origen a dos destinos"),
            [(0,1,"sensor",T("Readings","Lecturas"),"5"),(2,1,"ellipse",T("Validate","Validar"),"6"),
             (4,0,"database",T("Archive","Archivo"),"4"),(4,2,"mail",T("Alerts","Alertas"),"2")],
             (0, 1, "JSON"), (1, 2, null), (1, 3, null));
        Diagram(diagrams, "state", T("State machine", "Máquina de estados"), T("States and event transitions", "Estados y eventos de transición"),
            [(0,0,"pill",T("Idle","Inactivo"),"5"),(2,0,"pill",T("Running","Activo"),"4"),
             (2,2,"pill",T("Paused","En pausa"),"2"),(0,2,"pill",T("Stopped","Detenido"),"1")],
             (0, 1, T("Start", "Iniciar")), (1, 2, T("Pause", "Pausar")), (2, 3, T("Stop", "Detener")), (3, 0, T("Reset", "Reiniciar")));
        Diagram(infrastructure, "network", T("Network topology", "Topología de red"), T("Route traffic to LAN devices", "Conecta equipos de una LAN"),
            [(0,2,"router","Router","5"),(2,2,"network","Switch","6"),(4,0,"server",T("Server","Servidor"),"5"),
             (4,2,"screen",T("Workstation","Estación"),"4"),(4,4,"storage","NAS","2")],
             (0, 1, "LAN"), (1, 2, null), (1, 3, null), (1, 4, null));
        Diagram(infrastructure, "cloud", T("Cloud deployment", "Despliegue en nube"), T("Balance two API instances", "Reparte tráfico entre dos API"),
            [(0,1,"cloud",T("Load balancer","Balanceador"),"5"),(2,0,"server","API 01","6"),
             (2,2,"server","API 02","6"),(4,1,"database","PostgreSQL","4")],
             (0, 1, null), (0, 2, null), (1, 3, null), (2, 3, null));
        Diagram(infrastructure, "cpu", T("Hardware blocks", "Bloques de hardware"), T("CPU, memory and peripherals", "CPU, memoria y periféricos"),
            [(0,2,"sensor","Sensor","5"),(2,2,"cpu",T("Controller","Controlador"),"6"),
             (4,2,"box",T("Actuator","Actuador"),"4"),(2,0,"storage",T("Memory","Memoria"),"2")],
             (0, 1, "ADC"), (1, 2, "PWM"), (1, 3, "SPI"));
        Diagram(infrastructure, "radio", T("Communications", "Comunicaciones"), T("Publish and subscribe via MQTT", "Publicación y suscripción MQTT"),
            [(0,1,"radio",T("Publisher","Emisor"),"5"),(2,1,"server","Broker","6"),
             (4,0,"screen",T("Live view","Monitor"),"4"),(4,2,"database",T("History","Histórico"),"4")],
             (0, 1, "MQTT"), (1, 2, null), (1, 3, null));
        Diagram(infrastructure, "box", T("C4 context", "Contexto C4"), T("People and external systems", "Personas y sistemas externos"),
            [(0,1,"user",T("Operator","Operador"),"5"),(2,1,"box",T("System","Sistema"),"6"),
             (4,0,"shield",T("Identity","Identidad"),"4"),(4,2,"mail",T("Notifications","Avisos"),"2")],
             (0, 1, "HTTPS"), (1, 2, null), (1, 3, null));
        Diagram(diagrams,"lucide-git-branch",T("Approval decision","Decisión de aprobación"),T("Branch into acceptance or revision","Aprobar o solicitar cambios"),
            [(0,1,"pill",T("Request","Solicitud"),"5"),(2,1,"diamond",T("Valid?","¿Válida?"),"2"),
             (4,0,"rounded",T("Approve","Aprobar"),"4"),(4,2,"rounded",T("Revise","Revisar"),"1")],
            (0,1,null),(1,2,T("Yes","Sí")),(1,3,"No"));
        Diagram(diagrams,"lucide-users",T("Team hierarchy","Organigrama"),T("Teams and reporting lines","Equipos y responsables"),
            [(3,0,"user",T("Director","Dirección"),"6"),(1,2,"user",T("Engineering","Ingeniería"),"5"),(5,2,"user",T("Operations","Operaciones"),"4"),
             (0,4,"rounded","API","5"),(2,4,"rounded","Web","5"),(4,4,"rounded","SRE","4"),(6,4,"rounded",T("Support","Soporte"),"4")],
            (0,1,null),(0,2,null),(1,3,null),(1,4,null),(2,5,null),(2,6,null));
        Diagram(diagrams,"lucide-milestone",T("Release timeline","Cronograma de versión"),T("Milestones from design to delivery","Hitos desde el diseño hasta la entrega"),
            [(0,0,"pill",T("Design","Diseño"),"6"),(2,0,"pill",T("Prototype","Prototipo"),"5"),(4,0,"pill",T("Pilot","Piloto"),"2"),(6,0,"pill",T("Launch","Lanzamiento"),"4")],
            (0,1,"Q1"),(1,2,"Q2"),(2,3,"Q3"));
        Diagram(diagrams,"lucide-workflow",T("Incident response","Gestión de incidentes"),T("Triage, escalation and recovery","Diagnóstico, escalado y recuperación"),
            [(0,1,"radio",T("Alert","Alerta"),"1"),(2,1,"diamond",T("Critical?","¿Crítica?"),"2"),
             (4,0,"user",T("On call","Guardia"),"1"),(4,2,"queue",T("Service desk","Soporte"),"5"),(6,1,"pill",T("Resolved","Resuelta"),"4")],
            (0,1,null),(1,2,T("Yes","Sí")),(1,3,"No"),(2,4,null),(3,4,null));
        Diagram(infrastructure,"lucide-container",T("Kubernetes services","Servicios Kubernetes"),T("Ingress, pods and persistent data","Ingress, pods y datos persistentes"),
            [(0,1,"gateway","Ingress","5"),(2,1,"balancer","Service","6"),(4,0,"container","Pod A","5"),(4,2,"container","Pod B","5"),(6,1,"database","PostgreSQL","4")],
            (0,1,"HTTPS"),(1,2,null),(1,3,null),(2,4,"SQL"),(3,4,"SQL"));
        Diagram(infrastructure,"lucide-zap",T("Serverless events","Eventos sin servidor"),T("AWS functions, queues and storage","Funciones AWS, colas y almacenamiento"),
            [(0,1,"bucket","Amazon S3","4"),(2,1,"queue","Amazon SQS","2"),(4,1,"function","AWS Lambda","6"),(6,0,"database","DynamoDB","5"),(6,2,"logs","CloudWatch","5")],
            (0,1,T("Event","Evento")),(1,2,null),(2,3,null),(2,4,null));
        Diagram(infrastructure,"lucide-shield-check",T("Network zones","Zonas de red"),T("Public gateway and isolated services","Acceso público y servicios aislados"),
            [(0,1,"globe","Internet","5"),(2,1,"firewall","Firewall","1"),(4,1,"gateway","DMZ","2"),(6,0,"server","API","6"),(6,2,"key","VPN","4")],
            (0,1,"TLS"),(1,2,null),(2,3,"HTTPS"),(2,4,null));
        Diagram(infrastructure,"lucide-git-pull-request",T("CI/CD pipeline","Canalización CI/CD"),T("Build, test and deploy","Compilar, probar y desplegar"),
            [(0,0,"terminal","Git","5"),(2,0,"box",T("Build","Compilar"),"6"),(4,0,"shield",T("Test","Probar"),"2"),(6,0,"container",T("Deploy","Desplegar"),"4")],
            (0,1,"Push"),(1,2,null),(2,3,null));
        Diagram(infrastructure,"lucide-layers",T("C4 containers","Contenedores C4"),T("Application, API, cache and store","Aplicación, API, caché y datos"),
            [(0,1,"user",T("Customer","Cliente"),"5"),(2,1,"screen","Web","5"),(4,1,"server","REST API","6"),(6,0,"cache","Redis","2"),(6,2,"database","SQL","4")],
            (0,1,null),(1,2,"JSON"),(2,3,null),(2,4,null));
        Diagram(uml,"lucide-boxes",T("UML class model","Modelo de clases UML"),T("Classes, members and multiplicity","Clases, miembros y multiplicidad"),
            [(0,0,"class","Customer\n− id: UUID\n+ order()","5"),(2,0,"class","Order\n− date: Date\n+ total(): Money","6"),(4,0,"class","OrderLine\n− quantity: int\n+ price(): Money","4")],
            (0,1,"1 → 0..*"),(1,2,"1 → 1..*"));
        Diagram(uml,"lucide-user-round",T("UML use cases","Casos de uso UML"),T("Actor, actions and shared service","Actor, acciones y servicio común"),
            [(0,1,"user",T("Operator","Operador"),"5"),(2,0,"ellipse",T("View status","Ver estado"),"4"),(2,2,"ellipse",T("Edit device","Editar equipo"),"6"),(4,1,"ellipse",T("Sign in","Acceder"),"2")],
            (0,1,null),(0,2,null),(1,3,"«include»"),(2,3,"«include»"));
        Diagram(uml,"lucide-component",T("Component dependencies","Dependencias de componentes"),T("Modules and adapters","Módulos y adaptadores"),
            [(0,1,"box","UI","5"),(2,1,"box",T("Domain","Dominio"),"6"),(4,0,"class","«interface» Store\n+ save()","4"),(4,2,"class","«interface» Events\n+ emit()","4")],
            (0,1,null),(1,2,null),(1,3,null));
        Diagram(data,"lucide-database",T("ER · telemetry","ER · telemetría"),T("Devices and readings with SQL keys","Dispositivos y lecturas con claves SQL"),
            [(0,0,"entity","Device\nid INT PRIMARY KEY\nname TEXT NOT NULL","5"),(2,0,"entity","Reading\nid INT PRIMARY KEY\ndevice_id INT REFERENCES Device(id)\nvalue REAL\nrecorded TIMESTAMP","4")],
            (1,0,"N : 1"));
        Diagram(data,"lucide-table-2",T("ER · membership","ER · miembros"),T("Many-to-many join table","Tabla intermedia de muchos a muchos"),
            [(0,0,"entity","Person\nid INT PRIMARY KEY\nemail TEXT UNIQUE","5"),(2,0,"entity","Membership\npid INT REFERENCES Person(id)\ntid INT REFERENCES Team(id)\nPRIMARY KEY (pid, tid)","6"),(4,0,"entity","Team\nid INT PRIMARY KEY\nname TEXT NOT NULL","4")],
            (1,0,"N : 1"),(1,2,"N : 1"));
        Diagram(data,"lucide-filter",T("ETL pipeline","Proceso ETL"),T("Extract, transform and load","Extraer, transformar y cargar"),
            [(0,0,"database","SQL","5"),(0,2,"bucket","CSV","5"),(2,1,"function",T("Normalize","Normalizar"),"6"),(4,1,"database",T("Warehouse","Almacén"),"4"),(6,1,"screen","BI","2")],
            (0,2,null),(1,2,null),(2,3,null),(3,4,null));
        return list.OrderBy(t => t.Group == diagrams ? 0 : t.Group == infrastructure ? 1 : t.Group == uml ? 2 : 3).ToList();
    }
}
