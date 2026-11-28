-- =====================================================================================
-- Clasificación de las empresas de staging: sector, tipo y estado (#138b)
--
-- Ejecutar a mano en el SQL Editor de Supabase, como project owner, después de aplicar las
-- migraciones y el seed. No es una migración ni forma parte del seed: la referencia (los catálogos)
-- describe el producto; esto clasifica los datos de un entorno concreto.
--
-- Es idempotente: se puede ejecutar tantas veces como haga falta.
--
-- Falla ruidosamente. Si un catálogo o una empresa esperada no existen, lanza una excepción en lugar
-- de actualizar cero filas en silencio: un `update` que no toca nada es el modo de fallo más caro de
-- diagnosticar desde la interfaz, porque la pantalla simplemente no muestra los filtros.
--
-- Todo ocurre dentro de un único bloque `do`, así que los catálogos que falten y la clasificación se
-- confirman juntos; una excepción deja la base como estaba.
--
-- Al final, dos consultas de cobertura: cuántas empresas tienen los tres campos completos y cuáles
-- siguen pendientes, y el detalle empresa por empresa.
-- =====================================================================================

do $$
declare
    assignment  record;
    affected    integer;
    v_company   uuid;
    v_sector    uuid;
    v_type      uuid;
    v_state     uuid;
begin
    -- 1) Catálogos base, por si el entorno se creó sin re-ejecutar el seed.
    insert into app.company_sector (name, description, sort_order)
    select v.name, v.description, v.sort_order
    from (values
        ('Privado', 'Empresas de capital privado',      10),
        ('Público', 'Entidades del sector público',     20),
        ('Mixto',   'Capital mixto, público y privado', 30)
    ) as v(name, description, sort_order)
    where not exists (
        select 1 from app.company_sector s
        where lower(trim(s.name)) = lower(trim(v.name))
    );

    insert into app.company_type (name, description, sort_order)
    select v.name, v.description, v.sort_order
    from (values
        ('Pequeña', 'Hasta 50 trabajadores',       10),
        ('Mediana', 'Entre 51 y 200 trabajadores', 20),
        ('Grande',  'Más de 200 trabajadores',     30)
    ) as v(name, description, sort_order)
    where not exists (
        select 1 from app.company_type t
        where lower(trim(t.name)) = lower(trim(v.name))
    );

    if not exists (select 1 from app.country where code = 'VE') then
        raise exception 'Falta el país VE, del que dependen los estados; ejecute el seed antes';
    end if;

    insert into app.state (country_id, name)
    select country.id, v.name
    from (values ('Distrito Capital'), ('Miranda'), ('Carabobo')) as v(name)
    join app.country country on country.code = 'VE'
    where not exists (
        select 1 from app.state s
        where s.country_id = country.id and lower(trim(s.name)) = lower(trim(v.name))
    );

    -- 2) Asignación por nombre de empresa.
    for assignment in
        select * from (values
            ('Empresa Demo',     'Privado', 'Mediana', 'Distrito Capital'),
            ('Staging Tenant A', 'Privado', 'Grande',  'Miranda'),
            ('Staging Tenant B', 'Público', 'Pequeña', 'Carabobo')
        ) as m(company_name, sector_name, type_name, state_name)
    loop
        select id into v_sector from app.company_sector
         where lower(trim(name)) = lower(trim(assignment.sector_name));

        if v_sector is null then
            raise exception 'No existe el sector "%" que espera la clasificación',
                assignment.sector_name;
        end if;

        select id into v_type from app.company_type
         where lower(trim(name)) = lower(trim(assignment.type_name));

        if v_type is null then
            raise exception 'No existe el tipo "%" que espera la clasificación',
                assignment.type_name;
        end if;

        select id into v_state from app.state
         where lower(trim(name)) = lower(trim(assignment.state_name));

        if v_state is null then
            raise exception 'No existe el estado "%" que espera la clasificación',
                assignment.state_name;
        end if;

        select id into v_company from app.company
         where lower(trim(name)) = lower(trim(assignment.company_name));

        if v_company is null then
            raise exception 'No existe la empresa "%" que espera la clasificación',
                assignment.company_name;
        end if;

        update app.company
           set sector_id = v_sector,
               type_id   = v_type,
               state_id  = v_state
         where id = v_company;

        get diagnostics affected = row_count;

        if affected <> 1 then
            raise exception 'La empresa "%" se actualizó % veces, se esperaba 1',
                assignment.company_name, affected;
        end if;
    end loop;
end $$;

-- 3) Cobertura: cuántas empresas quedan completas y cuántas pendientes.
select count(*)                                                             as empresas,
       count(*) filter (where c.sector_id is not null
                          and c.type_id   is not null
                          and c.state_id  is not null)                      as completas,
       count(*) filter (where c.sector_id is null
                           or c.type_id   is null
                           or c.state_id  is null)                          as pendientes
from app.company c;

-- 4) Detalle empresa por empresa; las pendientes aparecen primero.
select c.name                             as empresa,
       coalesce(s.name,  '(sin sector)')  as sector,
       coalesce(t.name,  '(sin tipo)')    as tipo,
       coalesce(st.name, '(sin estado)')  as estado
from app.company c
left join app.company_sector s  on s.id  = c.sector_id
left join app.company_type   t  on t.id  = c.type_id
left join app.state          st on st.id = c.state_id
order by (c.sector_id is not null and c.type_id is not null and c.state_id is not null), c.name;
