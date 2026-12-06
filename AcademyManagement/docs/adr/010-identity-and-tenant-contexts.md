# ADR 010 — Identidad, membresías y contexto por operación

Estado: adoptado en la Fase 1.

Identity autentica a la persona mediante cookie. DirectoryDb es propietario de las tablas de usuarios, organizaciones y membresías. Cada asignación tiene clave academia/usuario/rol. Owner y Teacher son plantillas inmutables implementadas en código. El propietario puede incorporar profesores a su academia. La asignación a una cuenta existente conserva sus credenciales globales. La activación y la recuperación requieren un código de Identity de una hora entregado por el operador por un canal privado tras verificar al destinatario.

La ruta indica la academia solicitada. El servidor valida la identidad autenticada y la membresía activa en cada consulta y escritura. Cambiar de academia carga una página nueva. La lectura de configuración usa una instantánea transaccional y la edición usa una transacción serializable, versión optimista, filtro EF y auditoría. La FK compuesta de auditoría impide enlazar un perfil ajeno.

BusinessDb crea un contexto por operación y es propietario de perfiles y auditoría. Ambos contextos comparten la conexión y la transacción cuando una operación afecta a los dos. La propiedad de cada tabla queda reflejada en dos conjuntos de migraciones. Se aplican primero las del directorio y después las del negocio. Los nombres SQL siguen los nombres explícitos de EF en inglés. El acceso de plataforma, los roles editables, recepción y las políticas económicas quedan para sus hitos.

El bootstrap es un comando del operador local. Un bloqueo transaccional de PostgreSQL serializa intentos concurrentes. Repetir el alta con la misma academia y propietario conserva la cuenta existente. Una discrepancia de propietario requiere intervención.

El alta y la edición de una ficha de profesor permiten incorporar su cuenta desde la propia ficha. Los permisos de gestión de profesores y usuarios se comprueban en servidor. La identidad global, su membresía docente y la ficha se guardan en la misma transacción. La entrega del código de activación sigue a cargo del operador.
